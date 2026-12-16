using Course26.ApplicationCore;
using Google.Protobuf;
using Grpc.Core;

namespace Course26.Server;

// Maps the public protobuf contract to transport-independent application models.
public sealed class ChatEndpoint(IChatApplication application, CookieAuthentication cookies)
{
    static readonly JsonParser responseParser = new(
        JsonParser.Settings.Default.WithIgnoreUnknownFields(true));

    public async Task<T> Call<T>(string method, IMessage request, ServerCallContext context)
        where T : IMessage<T>, new()
    {
        var http = context.GetHttpContext();
        string origin = http.Request.Headers.Origin.ToString();
        string host = http.Request.Host.Value ?? "";
        if (origin != "" && origin != "http://" + host && origin != "https://" + host)
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Чужой origin"));

        try
        {
            bool cookieMode = http.Request.Headers["X-Course26-Auth"] == "cookie";
            string authorization = cookieMode
                ? await cookies.Authorize(http, method)
                : context.RequestHeaders.GetValue("authorization") ?? "";
            var response = await Invoke(method, request, authorization,
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                context.CancellationToken);
            if (cookieMode)
                cookies.Complete(http, method, response);
            return (T)responseParser.Parse(ChatJson.Write(response), new T().Descriptor);
        }
        catch (StackExchange.Redis.RedisException)
        {
            throw new RpcException(new Status(StatusCode.Unavailable, "Хранилище сессий недоступно"));
        }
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
            return await application.Invoke(method, input, authorization, ip, cancellation);
        }
        catch (ChatException e)
        {
            throw new RpcException(new Status((StatusCode)e.Code, e.Message));
        }
    }
}
