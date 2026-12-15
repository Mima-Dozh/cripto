using System.Text;
using Course26.ApplicationCore;
using Course26.Infrastructure;
using RabbitMQ.Client;

static class RabbitChecks
{
    sealed class Clock : TimeProvider
    {
        public long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
    public static EncryptedMessageFragment Fragment(string room, string id, string user) => new()
    {
        Room = room, Id = id, Sender = user == "alice" ? "bobby" : "alice",
        Recipient = user, V = 3, Part = 0, Parts = 1, Cipher = "ciphertext",
    };
    public static string Id(BrokerMessage packet) =>
        ChatJson.Read<EncryptedMessageFragment>(Encoding.UTF8.GetString(packet.Data)).Id;

    public static async Task Restart(string uri, string container)
    {
        string room = Guid.NewGuid().ToString("N");
        using var broker = new RabbitMessageBroker(uri);
        try
        {
            await broker.Ensure(room, "alice", "bobby");
            await broker.Send(room, "alice", Fragment(room, "acked", "alice"));
            await broker.Send(room, "bobby", Fragment(room, "unacked", "bobby"));
            await broker.Ack((await broker.Receive(room, "alice")).Reply);
            var pending = await broker.Receive(room, "bobby");
            var start = new System.Diagnostics.ProcessStartInfo("docker") { UseShellExecute = false };
            start.ArgumentList.Add("restart"); start.ArgumentList.Add(container);
            using var process = System.Diagnostics.Process.Start(start)!;
            await process.WaitForExitAsync();
            Check(process.ExitCode == 0, "Broker container did not restart");
            bool ready = false;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                try { await broker.Ensure(room, "alice", "bobby"); ready = true; break; }
                catch (Exception e) when (e is RabbitMQ.Client.Exceptions.RabbitMQClientException or IOException or TimeoutException)
                { await Task.Delay(1000); }
            }
            Check(ready, "Broker did not recover");
            Check((await broker.Receive(room, "alice")).Status == 408, "Broker restart resurrected ACKed ciphertext");
            var retry = await broker.Receive(room, "bobby");
            Check(retry.Status == 200 && retry.Data.SequenceEqual(pending.Data), "Broker restart lost pending ciphertext");
            await broker.Ack(retry.Reply);
            Console.WriteLine("RabbitMQ broker restart: ACKed block absent, unacknowledged block persisted, live client reconnected: OK");
        }
        finally { await broker.Remove(room, ["alice", "bobby"]); }
    }

    public static async Task Run(string uri)
    {
        string room = Guid.NewGuid().ToString("N");
        var clock = new Clock();
        await using var connection = await new ConnectionFactory { Uri = new Uri(uri) }.CreateConnectionAsync();
        await using var inspector = await connection.CreateChannelAsync();
        async Task<uint> Count(string user) =>
            (await inspector.QueueDeclarePassiveAsync(RabbitMessageBroker.Queue(room, user))).MessageCount;
        try
        {
            using (var broker = new RabbitMessageBroker(uri, clock))
            {
                await broker.Ensure(room, "alice", "bobby");
                await broker.Send(room, "bobby", Fragment(room, "offline", "bobby"));
                await broker.Send(room, "alice", Fragment(room, "online", "alice"));
                Check(await Count("alice") == 1 && await Count("bobby") == 1, "Publisher confirm lost data");
                var alice = await broker.Receive(room, "alice");
                Check(alice.Status == 200 && Id(alice) == "online", "Recipient routing failed");
                await broker.Ack(alice.Reply);
                Check(await Count("alice") == 0 && await Count("bobby") == 1,
                    "ACK must delete only its recipient's block");
                var bobby = await broker.Receive(room, "bobby");
                Check(bobby.Status == 200 && Id(bobby) == "offline", "Offline block lost");
                Check((await broker.Receive(room, "bobby")).Status == 408, "Pending block duplicated before timeout");
                clock.Seconds = 31;
                var retry = await broker.Receive(room, "bobby");
                Check(retry.Data.SequenceEqual(bobby.Data) && retry.Reply != bobby.Reply, "Expired receipt not requeued");
                try { await broker.Ack(bobby.Reply); throw new Exception("Stale ACK accepted"); }
                catch (BrokerException e) when (e.Code == 404) { }
                broker.Nack(retry.Reply);
                var again = await broker.Receive(room, "bobby");
                Check(again.Data.SequenceEqual(bobby.Data), "NACK lost ciphertext");
                // Dispose with an outstanding delivery; RabbitMQ must requeue it.
            }
            using (var restarted = new RabbitMessageBroker(uri))
            {
                await restarted.Ensure(room, "alice", "bobby");
                Check((await restarted.Receive(room, "alice")).Status == 408,
                    "ACKed ciphertext remained available after reconnect");
                var packet = await restarted.Receive(room, "bobby");
                Check(packet.Status == 200 && Id(packet) == "offline", "Disconnect lost unacknowledged block");
                await restarted.Ack(packet.Reply);
                Check(await Count("bobby") == 0, "ACK did not remove the block");
                await restarted.Send(room, "bobby", Fragment(room, "cleanup", "bobby"));
                var delivered = await restarted.Receive(room, "bobby");
                await restarted.Send(room, "bobby", Fragment(room, "retained", "bobby"));
                await restarted.Send(room, "bobby", Fragment(room, "cleanup", "bobby"));
                var identity = new DeliveredFragment(room, "bobby", "alice", "cleanup", 0);
                await restarted.Discard(identity);
                await restarted.Discard(identity);
                Check(await Count("bobby") == 1, "Idempotent cleanup removed an unrelated block");
                try { await restarted.Ack(delivered.Reply); throw new Exception("Cleanup left a live stale receipt"); }
                catch (BrokerException e) when (e.Code == 404) { }
                var retained = await restarted.Receive(room, "bobby");
                Check(Id(retained) == "retained", "Cleanup lost queued ciphertext");
                await restarted.Ack(retained.Reply);
                try
                {
                    await restarted.Send(room, "alice", Fragment(room, "wrong", "bobby"));
                    throw new Exception("Mismatched recipient accepted");
                }
                catch (ChatException e) when (e.Code == ErrorCode.InvalidArgument) { }
            }
            using (var reopened = new RabbitMessageBroker(uri))
            {
                await reopened.Ensure(room, "alice", "bobby");
                Check((await reopened.Receive(room, "bobby")).Status == 408,
                    "ACKed data replayed after restart");
            }
            Console.WriteLine("RabbitMQ: confirmed persistent publishing, recipient isolation, offline delivery, ACK deletion, timeout, NACK and reconnect: OK");
        }
        finally
        {
            using var cleanup = new RabbitMessageBroker(uri);
            await cleanup.Remove(room, ["alice", "bobby"]);
        }
    }
}
