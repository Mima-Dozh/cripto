using Course26.ApplicationCore;
using Course26.Infrastructure;
using Course26.Infrastructure.BrokerRpc;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;

namespace Course26.BrokerWorker;

public sealed record BrokerRole(bool Writes);

public sealed class BrokerService(RabbitMessageBroker broker, BrokerRole role) : BrokerTransport.BrokerTransportBase
{
    public override Task<Empty> Check(Empty request, ServerCallContext context) => Task.FromResult(new Empty());

    public override Task<Empty> Send(WorkerRequest request, ServerCallContext context) => Call(async () =>
    {
        RequireRole(writes: true);
        ValidateRoom(request);
        if (request.Fragment == null) throw new BrokerException(400, "Не указан фрагмент");
        await broker.Ensure(request.Room, request.Members);
        await broker.Send(request.Room, request.User, BrokerProtocol.Decode(request.Fragment));
        return new Empty();
    });

    public override Task<Packet> Receive(WorkerRequest request, ServerCallContext context) => Call(async () =>
    {
        RequireRole(writes: false);
        ValidateRoom(request);
        await broker.Ensure(request.Room, request.Members);
        var packet = await broker.Receive(request.Room, request.User);
        return new Packet { Data = ByteString.CopyFrom(packet.Data), Reply = packet.Reply, Status = packet.Status };
    });

    public override Task<Empty> Ack(WorkerRequest request, ServerCallContext context) => Call(async () =>
    {
        RequireRole(writes: false);
        await broker.Ack(request.Reply);
        return new Empty();
    });

    public override Task<Empty> Nack(WorkerRequest request, ServerCallContext context) => Call(() =>
    {
        RequireRole(writes: false);
        broker.Nack(request.Reply);
        return Task.FromResult(new Empty());
    });

    public override Task<Empty> Discard(WorkerRequest request, ServerCallContext context) => Call(async () =>
    {
        RequireRole(writes: false);
        ValidateRoom(request);
        if (request.Delivered is not { } fragment || fragment.Room != request.Room
            || fragment.Recipient != request.User || !request.Members.Contains(fragment.Sender)
            || fragment.Sender == fragment.Recipient || string.IsNullOrEmpty(fragment.MessageId))
            throw new BrokerException(400, "Неверный идентификатор доставленного блока");
        await broker.Ensure(request.Room, request.Members);
        await broker.Discard(BrokerProtocol.Decode(fragment));
        return new Empty();
    });

    public override Task<Empty> Remove(WorkerRequest request, ServerCallContext context) => Call(async () =>
    {
        await broker.Remove(request.Room, request.Members);
        return new Empty();
    });

    void RequireRole(bool writes)
    {
        if (role.Writes != writes)
            throw new RpcException(new Status(StatusCode.Unimplemented, "Метод недоступен для этой роли worker"));
    }

    static void ValidateRoom(WorkerRequest request)
    {
        if (string.IsNullOrEmpty(request.Room) || request.Members.Count != 2
            || request.Members.Any(string.IsNullOrEmpty) || request.Members.Distinct().Count() != 2
            || !request.Members.Contains(request.User))
            throw new BrokerException(400, "Неверная комната или получатель");
    }

    static async Task<T> Call<T>(Func<Task<T>> action)
    {
        try { return await action(); }
        catch (ChatException error) { throw BrokerProtocol.Error(error); }
        catch (BrokerException error) { throw BrokerProtocol.Error(error); }
        catch (Exception error) when (error is RabbitMQ.Client.Exceptions.RabbitMQClientException or TimeoutException or IOException)
        {
            throw BrokerProtocol.Error(new BrokerException(503, "RabbitMQ недоступен"));
        }
    }
}
