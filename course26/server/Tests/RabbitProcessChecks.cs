using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Course26.ApplicationCore;
using Course26.Infrastructure;
using Course26.Infrastructure.BrokerRpc;
using Grpc.Core;
using Grpc.Net.Client;
using Course26.Server.DataAccess;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;

static class RabbitProcessChecks
{
    sealed class Worker(string role, string uri) : IAsyncDisposable
    {
        Process? process;
        public readonly string Url = "http://127.0.0.1:" + FreePort();
        static int FreePort()
        {
            using var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            return ((IPEndPoint)socket.LocalEndpoint).Port;
        }
        public async Task Start()
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(Path.GetFullPath("server/BrokerWorker/bin/Release/net10.0/Course26.BrokerWorker.dll"));
            start.ArgumentList.Add(role);
            start.Environment["RABBITMQ_URI"] = uri;
            start.Environment["BROKER_WORKER_URL"] = Url;
            process = Process.Start(start)!;
            // Drain output without logging connection settings.
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            process.BeginOutputReadLine(); process.BeginErrorReadLine();
            using var channel = GrpcChannel.ForAddress(Url);
            var client = new BrokerTransport.BrokerTransportClient(channel);
            for (int i = 0; i < 100 && !process.HasExited; i++)
            {
                try { await client.CheckAsync(new(), deadline: DateTime.UtcNow.AddSeconds(1)); return; }
                catch (RpcException) { }
                await Task.Delay(100);
            }
            throw new Exception(role + " startup failed");
        }
        public async Task Crash()
        {
            if (process == null) return;
            if (!process.HasExited) { process.Kill(); await process.WaitForExitAsync(); }
            process.Dispose(); process = null;
        }
        public ValueTask DisposeAsync() => new(Crash());
    }
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    public static async Task Run(string uri)
    {
        string room = Guid.NewGuid().ToString("N");
        await using var producer = new Worker("producer", uri);
        await using var consumer = new Worker("consumer", uri);
        using var broker = new RemoteMessageBroker(producer.Url, consumer.Url);
        await broker.Ensure(room, "alice", "bobby");
        try
        {
            await consumer.Start();
            Check((await broker.Receive(room, "bobby")).Status == 408, "Consumer cannot start first");
            await consumer.Crash();
            await producer.Start();
            await broker.Send(room, "bobby", RabbitChecks.Fragment(room, "first", "bobby"));
            await broker.Send(room, "bobby", RabbitChecks.Fragment(room, "second", "bobby"));
            await producer.Crash();
            await consumer.Start();
            var first = await broker.Receive(room, "bobby");
            Check(RabbitChecks.Id(first) == "first", "Persistent publication lost");
            await broker.Ack(first.Reply);
            var pending = await broker.Receive(room, "bobby");
            Check(RabbitChecks.Id(pending) == "second", "Second block lost");
            await consumer.Crash();
            await consumer.Start();
            try { await broker.Ack(pending.Reply); throw new Exception("Stale ACK accepted"); }
            catch (BrokerException e) when (e.Code == 404) { }
            var retry = await broker.Receive(room, "bobby");
            Check(retry.Data.SequenceEqual(pending.Data), "Crash did not requeue pending block");
            broker.Nack(retry.Reply);
            await broker.Ack((await broker.Receive(room, "bobby")).Reply);
            await consumer.Crash(); await consumer.Start();
            Check((await broker.Receive(room, "bobby")).Status == 408, "ACKed block survived restart");
            await producer.Start();
            await CheckGrpcContract(room, broker, producer, consumer);
            await CheckAckRecovery(uri, room, broker, consumer);
            await broker.Remove(room);
            Console.WriteLine("RabbitMQ gRPC processes: contract, roles, error mapping, independent startup, SIGKILL/restart, stale ACK recovery without recipient, preserved pending blocks, NACK and deletion: OK");
        }
        finally
        {
            await consumer.Crash(); await producer.Crash();
            using var cleanup = new RabbitMessageBroker(uri);
            await cleanup.Remove(room, ["alice", "bobby"]);
        }
    }

    static async Task CheckGrpcContract(string room, RemoteMessageBroker broker, Worker producer, Worker consumer)
    {
        using var writerChannel = GrpcChannel.ForAddress(producer.Url);
        using var readerChannel = GrpcChannel.ForAddress(consumer.Url);
        var writer = new BrokerTransport.BrokerTransportClient(writerChannel);
        var reader = new BrokerTransport.BrokerTransportClient(readerChannel);
        async Task Reject(Func<Task> action, StatusCode status)
        {
            try { await action(); throw new Exception("Invalid gRPC call accepted"); }
            catch (RpcException error) when (error.StatusCode == status) { }
        }
        await Reject(async () => await reader.SendAsync(new()), StatusCode.Unimplemented);
        await Reject(async () => await writer.ReceiveAsync(new()), StatusCode.Unimplemented);
        await Reject(async () => await reader.AckAsync(new() { Reply = "missing" }), StatusCode.NotFound);
        await Reject(async () => await reader.DiscardAsync(new()
        {
            Room = room, User = "bobby", Members = { "alice", "bobby" },
        }), StatusCode.InvalidArgument);
        await Reject(async () => await writer.SendAsync(new()
        {
            Room = room, User = "bobby", Members = { "alice", "bobby" },
        }), StatusCode.InvalidArgument);
        try
        {
            await broker.Receive(room, "outsider");
            throw new Exception("Invalid recipient accepted");
        }
        catch (BrokerException error) when (error.Code == 400) { }
        var invalid = RabbitChecks.Fragment(room, "invalid", "bobby");
        invalid.V = 0;
        try
        {
            await broker.Send(room, "bobby", invalid);
            throw new Exception("Invalid fragment accepted");
        }
        catch (ChatException error) when (error.Code == ErrorCode.InvalidArgument) { }
        // Missing part and part zero must remain distinct over protobuf.
        foreach (uint? part in new uint?[] { null, 0, 7 })
        {
            var fragment = RabbitChecks.Fragment(room, "roundtrip", "bobby");
            fragment.Part = part;
            fragment.Parts = 9; fragment.Iv = "iv"; fragment.Delta = "delta";
            fragment.Tag = "tag"; fragment.Length = 123;
            await broker.Send(room, "bobby", fragment);
            var packet = await broker.Receive(room, "bobby");
            Check(System.Text.Encoding.UTF8.GetString(packet.Data) == ChatJson.Write(fragment),
                "Protobuf changed a fragment field");
            await broker.Ack(packet.Reply);
        }
        await using var offline = new Worker("producer", "amqp://127.0.0.1:1");
        await offline.Start(); // Check does not depend on RabbitMQ availability.
        using var unavailable = new RemoteMessageBroker(offline.Url, consumer.Url);
        await unavailable.Ensure(room, "alice", "bobby");
        try
        {
            await unavailable.Send(room, "bobby", RabbitChecks.Fragment(room, "offline", "bobby"));
            throw new Exception("Unavailable RabbitMQ accepted publication");
        }
        catch (BrokerException error) when (error.Code == 503) { }
    }

    static async Task CheckAckRecovery(string uri, string room, RemoteMessageBroker broker, Worker consumer)
    {
        string directory = Path.Combine(Path.GetTempPath(), "course26-ack-recovery-" + Guid.NewGuid());
        Database? db = null;
        try
        {
            db = new Database(directory);
            db.CreateRoom(room, "alice", "bobby", "Twofish", "CBC", "PKCS7");
            var security = new Security(new DiffieHellmanConfiguration(db));
            var sessions = new Sessions(security);
            ChatApplication Application() => new(db!, db!, broker, sessions, security,
                TimeProvider.System, NullLogger<ChatApplication>.Instance);
            var app = Application();
            Task<Response> Call(string method, Request request, string user = "alice") =>
                app.Invoke(method, request, "Bearer " + user, "test", default);
            async Task Join()
            {
                foreach (string user in new[] { "alice", "bobby" })
                    await Call("PublishKey", new() { Room = room, PublicKey = "4".PadLeft(512, '0') }, user);
            }
            await Join();
            EncryptedMessageFragment Fragment(uint part) => new()
            {
                Room = room, Sender = "alice", Recipient = "bobby", Id = new('a', 32),
                V = 3, Part = part, Parts = 2, Length = 16, Iv = new('1', 32),
                Delta = new('0', 32), Cipher = new('2', 32), Tag = new('3', 64),
            };
            await Call("RoomSend", new() { Room = room, EncryptedFragment = Fragment(0) });
            await Call("RoomSend", new() { Room = room, EncryptedFragment = Fragment(1) });
            await app.DispatchMessages(default);
            var packet = await Call("RoomReceive", new() { Room = room }, "bobby");
            Check(packet.Message?.Part == 0, "Wrong fragment in ACK recovery setup");
            // Fault at the exact boundary: durable client ACK committed, broker ACK not sent.
            db.Acknowledge(packet.Receipt);
            await consumer.Crash();
            db.Dispose(); db = new Database(directory); app = Application();
            // Include a duplicate behind an undelivered block, so purging or only checking the head fails.
            await broker.Send(room, "bobby", Fragment(0));
            await consumer.Start();
            await app.DispatchMessages(default);
            await using var connection = await new ConnectionFactory { Uri = new Uri(uri) }.CreateConnectionAsync();
            await using var inspector = await connection.CreateChannelAsync();
            var queue = await inspector.QueueDeclarePassiveAsync(RabbitMessageBroker.Queue(room, "bobby"));
            Check(queue.MessageCount == 1 && db.PendingBrokerAcks(32).Count == 0,
                "Restart left ACKed ciphertext or erased an unacknowledged block without recipient polling");
            // Both the cleanup and the remaining data survive another consumer restart.
            await consumer.Crash(); await consumer.Start();
            await Join();
            var retained = await Call("RoomReceive", new() { Room = room }, "bobby");
            Check(retained.Message?.Part == 1 && retained.Message.Cipher == Fragment(1).Cipher,
                "Cleanup removed or changed another part of the same message");
            await Call("RoomAck", new() { Room = room, Receipt = retained.Receipt }, "bobby");
            queue = await inspector.QueueDeclarePassiveAsync(RabbitMessageBroker.Queue(room, "bobby"));
            Check(queue.MessageCount == 0, "Final ACK did not empty the queue");
        }
        finally
        {
            db?.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    sealed class Sessions(IServerSecurity security) : ISessionStore
    {
        public Task InitializeAsync() => Task.CompletedTask;
        public Task CreateAsync(string hash, string user, TimeSpan lifetime) => Task.CompletedTask;
        public Task RemoveAsync(string hash) => Task.CompletedTask;
        public Task<string?> GetUserAsync(string hash) => Task.FromResult(
            new[] { "alice", "bobby" }.FirstOrDefault(user => security.Digest(user) == hash));
    }
}
