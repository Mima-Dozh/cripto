using System.Text;
using Course26.ApplicationCore;
using Course26.Infrastructure;
using Course26.Server.DataAccess;
using Microsoft.Extensions.Logging.Abstractions;

static class MessageDeliveryChecks
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
    static async Task Reject(Func<Task> action, ErrorCode code)
    {
        try { await action(); }
        catch (ChatException e) when (e.Code == code) { return; }
        throw new Exception("Expected " + code);
    }
    public static async Task Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), "course26-delivery-" + Guid.NewGuid());
        var broker = new TestBroker();
        var clock = new TestClock();
        Database? db = null;
        try
        {
            db = new Database(directory);
            var security = new Security(new DiffieHellmanConfiguration(db));
            var sessions = new Sessions(security);
            db.CreateRoom("room", "alice", "bobby", "Twofish", "CBC", "PKCS7");
            ChatApplication Application() => new(db!, db!, broker, sessions, security, clock, NullLogger<ChatApplication>.Instance);
            var app = Application();
            Task<Response> Call(string method, Request request, string user = "alice") =>
                app.Invoke(method, request, "Bearer " + user, "test", default);
            async Task Join()
            {
                foreach (var user in new[] { "alice", "bobby" })
                    await Call("PublishKey", new() { Room = "room", PublicKey = "4".PadLeft(512, '0') }, user);
            }
            EncryptedMessageFragment Fragment(string id, uint part = 0, uint parts = 1) => new()
            {
                Room = "room",
                Sender = "alice",
                Id = id,
                Part = part,
                Parts = parts,
                V = 3,
                Recipient = "bobby",
                Iv = new('1', 32),
                Delta = new('0', 32),
                Cipher = new('2', 32),
                Tag = new('3', 64),
                Length = (parts - 1) * 16 + 4,
            };
            Task<Response> Send(EncryptedMessageFragment e) => Call("RoomSend", new() { Room = e.Room, EncryptedFragment = e });
            Task<Response> Status(string id) => Call("RoomMessageStatus", new() { Room = "room", MessageId = id });
            await Join();
            string id = new('a', 32);
            var first = Fragment(id, 0, 2);
            Check((await Send(first)).Status == "queued", "Acceptance must follow durable enqueue");
            await Send(first);
            Check((await Status(id)).AcceptedParts == 1, "Retry duplicated a fragment");
            var addressed = Fragment(id, 1, 2); addressed.Recipient = "bobby";
            await Send(addressed);
            await Send(Fragment(id, 1, 2));
            var changed = Fragment(id, 0, 2); changed.Cipher = new('f', 32);
            changed.Recipient = "bobby";
            await Reject(() => Send(changed), ErrorCode.AlreadyExists);
            var wrongRecipient = Fragment(id, 0, 2); wrongRecipient.Recipient = "carol";
            await Reject(() => Send(wrongRecipient), ErrorCode.InvalidArgument);
            await Reject(() => Call("RoomMessageStatus", new() { Room = "room", MessageId = id }, "bobby"), ErrorCode.NotFound);
            broker.Unavailable = true;
            await app.DispatchMessages(default);
            Check((await Status(id)).Status == "queued", "Broker outage lost queued status");
            // Reopen SQLite and reconstruct the application: no process memory can rescue the outbox.
            db.Dispose(); db = new Database(directory); app = Application();
            broker.Unavailable = false; clock.Seconds += 3;
            await app.DispatchMessages(default);
            Check((await Status(id)).Status == "sent", "Outbox did not resume after restart");
            await Join();
            Check((await Send(first)).Status == "sent", "Retry must return the current sent status");
            var packet = await Call("RoomReceive", new() { Room = "room" }, "bobby");
            Check(packet.Message?.Id == id, "Wrong received message");
            Check((await Status(id)).Status != "delivered", "Receive is not delivery confirmation");
            await Reject(() => Call("RoomAck", new() { Room = "room", Receipt = packet.Receipt }), ErrorCode.NotFound);
            // Persist receipt, then crash API, then fail broker ACK after the DB commit.
            db.Dispose(); db = new Database(directory); app = Application();
            broker.FailAck = true;
            await Call("RoomAck", new() { Room = "room", Receipt = packet.Receipt }, "bobby");
            Check((await Status(id)).DeliveredParts == 1 && (await Status(id)).Status == "sent",
                "Partial multipart ACK incorrectly marked the whole message delivered");
            await Call("RoomAck", new() { Room = "room", Receipt = packet.Receipt }, "bobby");
            broker.FailAck = false;
            db.Dispose(); db = new Database(directory); app = Application();
            await app.DispatchMessages(default);
            Check(db.PendingBrokerAcks(32).Count == 0 && broker.Pending.Count == 1,
                "Background worker did not retry persisted broker ACK after API restart");
            await Join();
            var second = await Call("RoomReceive", new() { Room = "room" }, "bobby");
            await Call("RoomAck", new() { Room = "room", Receipt = second.Receipt }, "bobby");
            Check((await Status(id)).Status == "delivered", "All fragments ACKed but message not delivered");
            Check((await Send(first)).Status == "delivered", "Retry must return the terminal status");
            Check((await Status(id)).Status == "delivered", "Retry regressed terminal status");
            var addressedRetry = Fragment(id, 0, 2); addressedRetry.Recipient = "bobby";
            await Send(addressedRetry);
            Check((await Status(id)).Status == "delivered", "Repeated block changed delivery state");
            clock.Seconds += 61;
            await app.DispatchMessages(default);
            Check(broker.Pending.Count == 0, "Delivered payload was republished");

            // Broker accepted a record, but its response was lost: retry may duplicate RabbitMQ,
            // while DB identity and recipient ACK still produce one logical message.
            string ambiguousId = new('b', 32);
            var ambiguous = Fragment(ambiguousId);
            await Send(ambiguous);
            broker.LoseSendResponse = true;
            await app.DispatchMessages(default);
            Check((await Status(ambiguousId)).Status == "queued", "Ambiguous send was marked confirmed");
            broker.LoseSendResponse = false; clock.Seconds += 3;
            db.Dispose(); db = new Database(directory); app = Application();
            await app.DispatchMessages(default);
            Check(broker.Pending.Count == 2, "Expected realistic duplicate after lost RabbitMQ response");
            await Join();
            var retry = await Call("RoomReceive", new() { Room = "room" }, "bobby");
            await Call("RoomAck", new() { Room = "room", Receipt = retry.Receipt }, "bobby");
            Check((await Call("RoomReceive", new() { Room = "room" }, "bobby")).Message == null,
                "Duplicate suppression failed");
            Check(broker.Pending.Count == 0, "Duplicate delivery was not acknowledged");

            // A consumer restart invalidates the ACK handle after SQLite has committed delivery.
            // Cleanup must survive API restart/outage and preserve an unrelated queued fragment.
            var completed = Fragment(new('9', 32));
            var retained = Fragment(new('8', 32));
            await Send(completed); await Send(retained); await app.DispatchMessages(default);
            var completedPacket = await Call("RoomReceive", new() { Room = "room" }, "bobby");
            db.Acknowledge(completedPacket.Receipt);
            var stale = broker.Pending.Dequeue();
            broker.Pending.Enqueue(stale with { Reply = Guid.NewGuid().ToString("N") });
            broker.Pending.Enqueue(stale with { Reply = Guid.NewGuid().ToString("N") });
            broker.FailDiscard = true;
            db.Dispose(); db = new Database(directory); app = Application();
            await app.DispatchMessages(default);
            Check(db.PendingBrokerAcks(32).Count == 1 && broker.Pending.Count == 3,
                "Failed cleanup retired durable evidence or discarded queued data");
            broker.FailDiscard = false;
            await app.DispatchMessages(default);
            Check(db.PendingBrokerAcks(32).Count == 0 && broker.Pending.Count == 1,
                "Cleanup did not remove all delivered copies without recipient polling");
            await Join();
            var retainedPacket = await Call("RoomReceive", new() { Room = "room" }, "bobby");
            Check(retainedPacket.Message?.Id == retained.Id, "Cleanup lost an unacknowledged block");
            await Call("RoomAck", new() { Room = "room", Receipt = retainedPacket.Receipt }, "bobby");

            string cancelledId = new('c', 32);
            await Call("RoomCancel", new() { Room = "room", Id = cancelledId });
            db.Dispose(); db = new Database(directory); app = Application(); await Join();
            await Reject(() => Send(Fragment(cancelledId)), ErrorCode.FailedPrecondition);
            Check((await Status(cancelledId)).Status == "cancelled", "Cancellation tombstone lost on restart");
            string pendingId = new('d', 32);
            await Send(Fragment(pendingId)); await app.DispatchMessages(default);
            await Call("RoomCancel", new() { Room = "room", Id = pendingId });
            Check((await Call("RoomReceive", new() { Room = "room" }, "bobby")).Message == null,
                "Cancelled message was delivered");
            // Send exactly one numbered cipher block per request.
            string blocksId = new('1', 32);
            EncryptedMessageFragment Block(uint part) => new()
            {
                V = 3,
                Room = "room",
                Sender = "alice",
                Recipient = "bobby",
                Id = blocksId,
                Part = part,
                Parts = 2,
                Length = 16,
                Iv = new('1', 32),
                Delta = new('0', 32),
                Cipher = new('2', 32),
                Tag = new('3', 64)
            };
            var invalid = Block(0); invalid.V = 0;
            await Reject(() => Send(invalid), ErrorCode.InvalidArgument);
            invalid = Block(0); invalid.Recipient = "";
            await Reject(() => Send(invalid), ErrorCode.InvalidArgument);
            invalid = Block(0); invalid.Cipher = new('2', 64);
            await Reject(() => Send(invalid), ErrorCode.InvalidArgument);
            invalid = Block(2);
            await Reject(() => Send(invalid), ErrorCode.InvalidArgument);
            invalid = Block(0); invalid.Parts = 3;
            await Reject(() => Send(invalid), ErrorCode.InvalidArgument);
            await Send(Block(1));
            invalid = Block(0); invalid.Iv = new('f', 32);
            await Reject(() => Send(invalid), ErrorCode.AlreadyExists);
            await Send(Block(0)); await Send(Block(0));
            Check((await Status(blocksId)).AcceptedParts == 2, "Duplicate cipher block was inserted");
            await app.DispatchMessages(default);
            for (int i = 0; i < 2; i++)
            {
                var blockPacket = await Call("RoomReceive", new() { Room = "room" }, "bobby");
                Check(blockPacket.Message?.V == 3 && blockPacket.Message.Cipher.Length == 32, "Block protocol lost in transport");
                await Call("RoomAck", new() { Room = "room", Receipt = blockPacket.Receipt }, "bobby");
            }
            Check((await Status(blocksId)).Status == "delivered", "Cipher blocks never reached delivered");
            var many = Block(600); many.Id = new('2', 32); many.Parts = 1001; many.Length = 16000;
            await Send(many);
            await Call("RoomCancel", new() { Room = "room", Id = many.Id });

            // A large message must not hold later messages behind every one of its blocks.
            string bulkId = new('4', 32), shortId = new('5', 32);
            for (uint part = 0; part < 40; part++) await Send(Fragment(bulkId, part, 40));
            await Send(Fragment(shortId));
            broker.Unavailable = true;
            Check(!await app.DispatchMessages(default), "Broker outage caused a busy retry loop");
            broker.Unavailable = false;
            clock.Seconds += 3;
            Check(await app.DispatchMessages(default), "Full batch did not request immediate continuation");
            Check(broker.Pending.Any(packet =>
                ChatJson.Read<EncryptedMessageFragment>(Encoding.UTF8.GetString(packet.Data)).Id == shortId),
                "A later short message was starved by the large message");
            int batches = 1;
            while (await app.DispatchMessages(default))
                Check(++batches < 10, "Outbox drain did not finish");
            Check(broker.Pending.Count == 41, "Backlog did not drain without advancing the clock");
            for (int i = 0; i < 41; i++)
            {
                var delivered = await Call("RoomReceive", new() { Room = "room" }, "bobby");
                await Call("RoomAck", new() { Room = "room", Receipt = delivered.Receipt }, "bobby");
            }
            Check((await Status(bulkId)).Status == "delivered" && (await Status(shortId)).Status == "delivered",
                "Consecutive messages did not both reach delivered");

            // Confirmed durable publications must not create periodic duplicate ciphertext.
            string lostId = new('e', 32);
            await Send(Fragment(lostId)); await app.DispatchMessages(default);
            clock.Seconds += 61; await app.DispatchMessages(default);
            Check(broker.Pending.Count == 1, "Confirmed message was republished unnecessarily");
            await Call("RoomClose", new() { Room = "room" });
            Check((await Status(lostId)).Status == "cancelled", "Closed room left pending delivery active");
        }
        finally
        {
            db?.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
        Console.WriteLine("Durable delivery: idempotency, conflicts, multipart ACK, broker outage, API restart, lost send/ACK response, deduplication, replay and cancellation: OK");
    }
    sealed class TestClock : TimeProvider
    {
        public long Seconds = 100;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    sealed class Sessions(IServerSecurity security) : ISessionStore
    {
        public Task InitializeAsync() => Task.CompletedTask;
        public Task CreateAsync(string hash, string user, TimeSpan lifetime) => Task.CompletedTask;
        public Task RemoveAsync(string hash) => Task.CompletedTask;
        public Task<string?> GetUserAsync(string hash) => Task.FromResult(new[] { "alice", "bobby" }.FirstOrDefault(user => security.Digest(user) == hash));
    }
    sealed class TestBroker : IMessageBroker
    {
        public bool Unavailable, FailAck, FailDiscard, LoseSendResponse;
        public Queue<BrokerMessage> Pending = new();
        public Task InitializeAsync() => Task.CompletedTask;
        public Task Ensure(string id, IReadOnlyList<string> members) => Task.CompletedTask;
        public Task Remove(string room) { Pending.Clear(); return Task.CompletedTask; }
        public Task Send(string room, string user, EncryptedMessageFragment fragment)
        {
            if (Unavailable) throw new BrokerException(503, "offline");
            Pending.Enqueue(new(Encoding.UTF8.GetBytes(ChatJson.Write(fragment)), Guid.NewGuid().ToString("N"), 200));
            if (LoseSendResponse) throw new BrokerException(503, "response lost");
            return Task.CompletedTask;
        }
        public Task<BrokerMessage> Receive(string room, string user) => Task.FromResult(Pending.Count == 0 ? new BrokerMessage([], "", 408) : Pending.Peek());
        public Task Ack(string reply)
        {
            if (FailAck) throw new BrokerException(503, "ACK failed");
            if (Pending.Count == 0 || Pending.Peek().Reply != reply) throw new BrokerException(404, "expired");
            Pending.Dequeue(); return Task.CompletedTask;
        }
        public Task Discard(DeliveredFragment delivered)
        {
            if (FailDiscard) throw new BrokerException(503, "cleanup failed");
            Pending = new(Pending.Where(packet =>
            {
                var fragment = ChatJson.Read<EncryptedMessageFragment>(Encoding.UTF8.GetString(packet.Data));
                return fragment.Room != delivered.Room || fragment.Recipient != delivered.Recipient
                    || fragment.Sender != delivered.Sender || fragment.Id != delivered.MessageId
                    || fragment.Part != delivered.Part;
            }));
            return Task.CompletedTask;
        }
        public void Nack(string reply) { }
    }
}
