using Course26.ApplicationCore;
using Google.Protobuf;
using Grpc.Core;

namespace Course26.Server;

// Maps the public protobuf contract to transport-independent application models.
public sealed class ChatEndpoint(IChatApplication application)
{
    static readonly JsonParser responseParser = new(
        JsonParser.Settings.Default.WithIgnoreUnknownFields(true));

    public static IMessage ToWire(ApplicationCore.Response response,
        Google.Protobuf.Reflection.MessageDescriptor descriptor) =>
        responseParser.Parse(ChatJson.Write(response), descriptor);

    public async Task<T> Native<T>(string method, IMessage request, ServerCallContext context)
        where T : IMessage<T>, new()
    {
        var response = await Invoke(method, request,
            context.RequestHeaders.GetValue("authorization") ?? "",
            context.GetHttpContext().Connection.RemoteIpAddress?.ToString() ?? "unknown",
            context.CancellationToken);
        return (T)ToWire(response, new T().Descriptor);
    }

    public async Task<ApplicationCore.Response> Invoke(
        string method,
        IMessage request,
        string authorization,
        string ip,
        CancellationToken cancellation
    )
    {
        try
        {
            var input = ChatJson.Read<ApplicationCore.Request>(
                JsonFormatter.Default.Format(request)
            );
            if (request is SendMessageRequest message)
            {
                input.HasMessageDelta = message.HasDelta;
                input.EncryptedFragment = new()
                {
                    Room = message.Room, Sender = message.User, Cipher = message.EncryptedMessage,
                    Iv = message.Iv, Delta = message.HasDelta ? message.Delta : new string('0', 32),
                    Id = message.MessageId, Part = message.HasPart ? message.Part : null,
                    Parts = message.Parts, Length = message.Length, Tag = message.Tag,
                    V = message.V, Recipient = message.Recipient,
                };
            }
            var result = await application.Invoke(method, input, authorization, ip, cancellation);
            return result;
        }
        catch (ChatException e)
        {
            throw new RpcException(new Status((StatusCode)e.Code, e.Message));
        }
    }
}
