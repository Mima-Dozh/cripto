using System.Collections.Concurrent;
using Course26.ApplicationCore;
using Course26.Infrastructure.BrokerRpc;
using Grpc.Core;
using Grpc.Net.Client;

namespace Course26.Infrastructure;

// Room membership comes from SQLite during API startup. Workers declare RabbitMQ queues lazily.
public sealed class RemoteMessageBroker : IMessageBroker, IDisposable
{
    readonly GrpcChannel writerChannel;
    readonly GrpcChannel readerChannel;
    readonly BrokerTransport.BrokerTransportClient writer;
    readonly BrokerTransport.BrokerTransportClient reader;
    readonly ConcurrentDictionary<string, string[]> rooms = new();

    public RemoteMessageBroker(string producerUrl, string consumerUrl)
    {
        writerChannel = GrpcChannel.ForAddress(producerUrl);
        readerChannel = GrpcChannel.ForAddress(consumerUrl);
        writer = new(writerChannel);
        reader = new(readerChannel);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task Ensure(string id, string a, string b) => Ensure(id, new[] { a, b });

    public Task Ensure(string id, IReadOnlyList<string> members)
    {
        rooms[id] = members.ToArray();
        return Task.CompletedTask;
    }

    WorkerRequest Request(string room, string user = "")
    {
        if (!rooms.TryGetValue(room, out var members))
            throw new BrokerException(404, "Чат не найден");
        return new() { Room = room, User = user, Members = { members } };
    }

    static async Task<T> Call<T>(Func<DateTime, AsyncUnaryCall<T>> invoke)
    {
        try
        {
            using var call = invoke(DateTime.UtcNow.AddSeconds(60));
            return await call.ResponseAsync;
        }
        catch (RpcException error) { throw BrokerProtocol.Error(error); }
    }

    public async Task Send(string room, string user, EncryptedMessageFragment fragment)
    {
        var request = Request(room, user);
        request.Fragment = BrokerProtocol.Encode(fragment);
        await Call(deadline => writer.SendAsync(request, deadline: deadline));
    }

    public async Task<BrokerMessage> Receive(string room, string user)
    {
        var request = Request(room, user);
        var packet = await Call(deadline => reader.ReceiveAsync(request, deadline: deadline));
        return new(packet.Data.ToByteArray(), packet.Reply, packet.Status);
    }

    public async Task Ack(string reply) =>
        await Call(deadline => reader.AckAsync(new() { Reply = reply }, deadline: deadline));

    public async Task Discard(DeliveredFragment fragment)
    {
        var request = Request(fragment.Room, fragment.Recipient);
        request.Delivered = BrokerProtocol.Encode(fragment);
        await Call(deadline => reader.DiscardAsync(request, deadline: deadline));
    }

    public void Nack(string reply) =>
        Call(deadline => reader.NackAsync(new() { Reply = reply }, deadline: deadline)).GetAwaiter().GetResult();

    public async Task Remove(string room)
    {
        // Stop outstanding reads before deleting the queues. A failed operation can be retried.
        var request = Request(room);
        await Call(deadline => reader.RemoveAsync(request, deadline: deadline));
        await Call(deadline => writer.RemoveAsync(request, deadline: deadline));
        rooms.TryRemove(room, out _);
    }

    public void Dispose()
    {
        writerChannel.Dispose();
        readerChannel.Dispose();
    }
}
