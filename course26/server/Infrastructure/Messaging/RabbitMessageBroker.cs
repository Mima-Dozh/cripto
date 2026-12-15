using System.Text;
using Course26.ApplicationCore;
using RabbitMQ.Client;

namespace Course26.Infrastructure;

// Channels and delivery tags belong to this process. A disconnect requeues unacknowledged blocks.
public sealed class RabbitMessageBroker(string uri, TimeProvider? clock = null) : IMessageBroker, IDisposable
{
    readonly TimeProvider time = clock ?? TimeProvider.System;
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Dictionary<string, string[]> rooms = [];
    readonly HashSet<string> closed = [];
    readonly Dictionary<string, Inbox> inboxes = [];
    readonly Dictionary<string, Inbox> receipts = [];
    IConnection? connection;
    IChannel? publisher;

    sealed class Inbox(string queue, IChannel channel)
    {
        public readonly string Queue = queue;
        public readonly IChannel Channel = channel;
        public BasicGetResult? Pending;
        public string Receipt = "";
        public long Delivered;
    }

    public static string Exchange(string room) => "course26.room." + room;
    public static string Queue(string room, string user) => Exchange(room) + "." + user;

    async Task Connect()
    {
        if (connection?.IsOpen == true && publisher?.IsOpen == true) return;
        foreach (var inbox in inboxes.Values) await inbox.Channel.DisposeAsync();
        inboxes.Clear();
        receipts.Clear();
        if (publisher != null) await publisher.DisposeAsync();
        if (connection != null) await connection.DisposeAsync();
        connection = await new ConnectionFactory
        {
            Uri = new Uri(uri), AutomaticRecoveryEnabled = false,
            RequestedConnectionTimeout = TimeSpan.FromSeconds(10),
        }.CreateConnectionAsync();
        publisher = await connection.CreateChannelAsync(new CreateChannelOptions(
            publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));
    }

    public async Task InitializeAsync()
    {
        await gate.WaitAsync();
        try { await Connect(); }
        finally { gate.Release(); }
    }

    public Task Ensure(string room, string a, string b) => Ensure(room, new[] { a, b });

    public async Task Ensure(string room, IReadOnlyList<string> members)
    {
        if (members.Count != 2 || members.Any(string.IsNullOrWhiteSpace) || members[0] == members[1])
            throw new BrokerException(400, "В комнате должны быть два разных участника");
        await gate.WaitAsync();
        try
        {
            if (closed.Contains(room)) throw new BrokerException(404, "Чат закрыт");
            if (rooms.TryGetValue(room, out var previous) && !previous.SequenceEqual(members))
                throw new BrokerException(409, "Участники комнаты изменились");
            await Connect();
            await publisher!.ExchangeDeclareAsync(Exchange(room), ExchangeType.Direct, durable: true);
            foreach (string user in members)
            {
                await publisher!.QueueDeclareAsync(Queue(room, user), durable: true, exclusive: false, autoDelete: false);
                await publisher!.QueueBindAsync(Queue(room, user), Exchange(room), user);
            }
            rooms[room] = members.ToArray();
        }
        finally { gate.Release(); }
    }

    void Validate(string room, string user)
    {
        if (closed.Contains(room) || !rooms.TryGetValue(room, out var members) || !members.Contains(user))
            throw new BrokerException(404, "Чат не найден");
    }

    public async Task Send(string room, string user, EncryptedMessageFragment fragment)
    {
        await gate.WaitAsync();
        try
        {
            Validate(room, user);
            if (fragment.V != 3 || fragment.Room != room || fragment.Recipient != user)
                throw new ChatException(ErrorCode.InvalidArgument, "Неверный формат или получатель блока");
            await Connect();
            // Await publisher confirm; mandatory publishing rejects missing routes.
            await publisher!.BasicPublishAsync(Exchange(room), fragment.Recipient, mandatory: true,
                new BasicProperties { Persistent = true, ContentType = "application/json", MessageId = fragment.Id },
                Encoding.UTF8.GetBytes(ChatJson.Write(fragment)));
        }
        finally { gate.Release(); }
    }

    void Clear(Inbox inbox)
    {
        receipts.Remove(inbox.Receipt);
        inbox.Pending = null;
        inbox.Receipt = "";
    }

    public async Task<BrokerMessage> Receive(string room, string user)
    {
        await gate.WaitAsync();
        try
        {
            Validate(room, user);
            await Connect();
            string queue = Queue(room, user);
            if (inboxes.TryGetValue(queue, out var stale) && !stale.Channel.IsOpen)
            {
                Clear(stale);
                await stale.Channel.DisposeAsync();
                inboxes.Remove(queue);
            }
            if (!inboxes.TryGetValue(queue, out var inbox))
            {
                inbox = new(queue, await connection!.CreateChannelAsync());
                inboxes[queue] = inbox;
            }
            if (inbox.Pending != null)
            {
                if (time.GetElapsedTime(inbox.Delivered) < TimeSpan.FromSeconds(30)) return new([], "", 408);
                await inbox.Channel.BasicNackAsync(inbox.Pending.DeliveryTag, multiple: false, requeue: true);
                Clear(inbox);
            }
            var record = await inbox.Channel.BasicGetAsync(queue, autoAck: false);
            if (record == null) return new([], "", 408);
            var fragment = ChatJson.Read<EncryptedMessageFragment>(Encoding.UTF8.GetString(record.Body.Span));
            if (fragment.V != 3 || fragment.Room != room || fragment.Recipient != user)
            {
                await inbox.Channel.BasicNackAsync(record.DeliveryTag, multiple: false, requeue: false);
                throw new BrokerException(503, "Неверная адресация блока в очереди");
            }
            inbox.Pending = record;
            inbox.Receipt = Guid.NewGuid().ToString("N");
            inbox.Delivered = time.GetTimestamp();
            receipts[inbox.Receipt] = inbox;
            return new(record.Body.ToArray(), inbox.Receipt, 200);
        }
        finally { gate.Release(); }
    }

    public async Task Ack(string reply)
    {
        await gate.WaitAsync();
        try
        {
            if (!receipts.TryGetValue(reply, out var inbox) || inbox.Pending == null || !inbox.Channel.IsOpen)
                throw new BrokerException(404, "Квитанция истекла");
            await inbox.Channel.BasicAckAsync(inbox.Pending.DeliveryTag, multiple: false);
            // AMQP ACK has no reply. This same-channel RPC is a barrier: the broker processed ACK.
            await inbox.Channel.QueueDeclarePassiveAsync(inbox.Queue);
            Clear(inbox);
        }
        catch
        {
            // An uncertain ACK cannot safely reuse a delivery tag. Closing requeues any surviving block.
            if (receipts.TryGetValue(reply, out var inbox))
            {
                Clear(inbox);
                inboxes.Remove(inbox.Queue);
                await inbox.Channel.DisposeAsync();
            }
            throw;
        }
        finally { gate.Release(); }
    }

    public void Nack(string reply) => Reject(reply).GetAwaiter().GetResult();

    static bool Matches(BasicGetResult record, DeliveredFragment delivered)
    {
        var fragment = ChatJson.Read<EncryptedMessageFragment>(Encoding.UTF8.GetString(record.Body.Span));
        return fragment.Room == delivered.Room && fragment.Recipient == delivered.Recipient
            && fragment.Sender == delivered.Sender && fragment.Id == delivered.MessageId
            && fragment.Part == delivered.Part;
    }

    // Only durable delivery evidence from the API can authorize this operation.
    // A separate channel holds unrelated records unacknowledged until the snapshot is scanned;
    // requeueing them immediately would repeatedly return the same head of the queue.
    public async Task Discard(DeliveredFragment delivered)
    {
        await gate.WaitAsync();
        string queue = Queue(delivered.Room, delivered.Recipient);
        try
        {
            Validate(delivered.Room, delivered.Recipient);
            await Connect();
            if (inboxes.TryGetValue(queue, out var inbox) && inbox.Pending is { } pending
                && Matches(pending, delivered))
            {
                await inbox.Channel.BasicAckAsync(pending.DeliveryTag, multiple: false);
                await inbox.Channel.QueueDeclarePassiveAsync(queue);
                Clear(inbox);
            }
            await using var scan = await connection!.CreateChannelAsync();
            uint remaining = (await scan.QueueDeclarePassiveAsync(queue)).MessageCount;
            ulong lastRetainedTag = 0;
            while (remaining-- > 0)
            {
                var record = await scan.BasicGetAsync(queue, autoAck: false);
                if (record == null) break;
                if (Matches(record, delivered))
                    await scan.BasicAckAsync(record.DeliveryTag, multiple: false);
                else
                    lastRetainedTag = record.DeliveryTag;
            }
            if (lastRetainedTag != 0)
                await scan.BasicNackAsync(lastRetainedTag, multiple: true, requeue: true);
            // Confirm all ACK/NACK operations before retiring the durable cleanup task.
            await scan.QueueDeclarePassiveAsync(queue);
        }
        catch
        {
            if (inboxes.TryGetValue(queue, out var inbox) && inbox.Pending is { } pending
                && Matches(pending, delivered))
            {
                Clear(inbox);
                inboxes.Remove(queue);
                await inbox.Channel.DisposeAsync();
            }
            throw;
        }
        finally { gate.Release(); }
    }

    async Task Reject(string reply)
    {
        await gate.WaitAsync();
        try
        {
            if (!receipts.TryGetValue(reply, out var inbox) || inbox.Pending == null) return;
            if (inbox.Channel.IsOpen)
                await inbox.Channel.BasicNackAsync(inbox.Pending.DeliveryTag, multiple: false, requeue: true);
            Clear(inbox);
        }
        finally { gate.Release(); }
    }

    public async Task Remove(string room, IReadOnlyList<string> members)
    {
        await gate.WaitAsync();
        try { rooms.TryAdd(room, members.ToArray()); }
        finally { gate.Release(); }
        await Remove(room);
    }

    public async Task Remove(string room)
    {
        await gate.WaitAsync();
        try
        {
            await Connect();
            if (rooms.TryGetValue(room, out var members))
            {
                foreach (string user in members)
                {
                    string queue = Queue(room, user);
                    if (inboxes.Remove(queue, out var inbox))
                    {
                        Clear(inbox);
                        await inbox.Channel.DisposeAsync();
                    }
                    await publisher!.QueueDeleteAsync(queue, ifUnused: false, ifEmpty: false);
                }
            }
            await publisher!.ExchangeDeleteAsync(Exchange(room));
            closed.Add(room);
            rooms.Remove(room);
        }
        finally { gate.Release(); }
    }

    public void Dispose()
    {
        foreach (var inbox in inboxes.Values) inbox.Channel.Dispose();
        publisher?.Dispose();
        connection?.Dispose();
        gate.Dispose();
    }
}
