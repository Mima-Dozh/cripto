using Course26.ApplicationCore;
using Course26.Infrastructure.BrokerRpc;
using Grpc.Core;

namespace Course26.Infrastructure;

public static class BrokerProtocol
{
    public static Fragment Encode(EncryptedMessageFragment value)
    {
        var result = new Fragment
        {
            Recipient = value.Recipient, V = value.V, Room = value.Room, Sender = value.Sender,
            Id = value.Id, Parts = value.Parts, Iv = value.Iv, Delta = value.Delta,
            Length = value.Length, Cipher = value.Cipher, Tag = value.Tag,
        };
        if (value.Part is { } part) result.Part = part;
        return result;
    }

    public static EncryptedMessageFragment Decode(Fragment value) => new()
    {
        Recipient = value.Recipient, V = value.V, Room = value.Room, Sender = value.Sender,
        Id = value.Id, Part = value.HasPart ? value.Part : null, Parts = value.Parts,
        Iv = value.Iv, Delta = value.Delta, Length = value.Length, Cipher = value.Cipher, Tag = value.Tag,
    };

    public static Delivery Encode(DeliveredFragment value) => new()
    {
        Room = value.Room, Recipient = value.Recipient, Sender = value.Sender,
        MessageId = value.MessageId, Part = value.Part,
    };

    public static DeliveredFragment Decode(Delivery value) =>
        new(value.Room, value.Recipient, value.Sender, value.MessageId, value.Part);

    public static RpcException Error(BrokerException error) => new(
        new Status(error.Code switch
        {
            400 => StatusCode.InvalidArgument,
            404 => StatusCode.NotFound,
            409 => StatusCode.AlreadyExists,
            _ => StatusCode.Unavailable,
        }, error.Message), new Metadata { { "broker-error-code", error.Code.ToString() } });

    public static RpcException Error(ChatException error) => new(
        new Status((StatusCode)error.Code, error.Message),
        new Metadata { { "application-error", "true" } });

    public static Exception Error(RpcException error)
    {
        if (error.Trailers.GetValue("application-error") == "true")
            return new ChatException((ErrorCode)error.StatusCode, error.Status.Detail);
        if (int.TryParse(error.Trailers.GetValue("broker-error-code"), out int code))
            return new BrokerException(code, error.Status.Detail);
        return new BrokerException(503, "RabbitMQ worker недоступен");
    }
}
