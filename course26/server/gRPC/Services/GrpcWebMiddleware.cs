using System.Buffers.Binary;
using System.Text;
using Google.Protobuf;
using Grpc.Core;

namespace Course26.Server;

public sealed class GrpcWebMiddleware(
    ChatEndpoint application,
    ServerOptions options,
    CookieAuthentication cookies
) : IMiddleware
{
    static void Require(
        bool condition,
        string message,
        StatusCode code = StatusCode.InvalidArgument
    )
    {
        if (!condition)
            throw new RpcException(new Status(code, message));
    }

    static readonly Dictionary<string, Google.Protobuf.Reflection.MethodDescriptor> routes =
        new[] { Chat.Descriptor, Auth.Descriptor, KeyExchange.Descriptor, Account.Descriptor, Contacts.Descriptor, Rooms.Descriptor }.SelectMany(service => service.Methods)
            .ToDictionary(method => "/" + method.Service.FullName + "/" + method.Name,
                StringComparer.Ordinal);

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers.ContentSecurityPolicy =
            "default-src 'self'; script-src 'self'; worker-src 'self'; "
            + "img-src 'self' blob:; media-src blob:; style-src 'self'; "
            + "connect-src 'self'; object-src 'none'; base-uri 'none'; "
            + "frame-ancestors 'none'";
        if (
            context.Connection.LocalPort != options.Port
            || context.Request.Method != "POST"
            || !(context.Request.Path.Value!.StartsWith("/course26.Chat/", StringComparison.Ordinal)
                || context.Request.Path.Value!.StartsWith("/course26.Auth/", StringComparison.Ordinal)
                || context.Request.Path.Value!.StartsWith("/course26.KeyExchange/", StringComparison.Ordinal)
                || context.Request.Path.Value!.StartsWith("/course26.Account/", StringComparison.Ordinal)
                || context.Request.Path.Value!.StartsWith("/course26.Contacts/", StringComparison.Ordinal)
                || context.Request.Path.Value!.StartsWith("/course26.Rooms/", StringComparison.Ordinal))
        )
        {
            await next(context);
            return;
        }
        Status status = Status.DefaultSuccess;
        IMessage? response = null;
        try
        {
            string origin = context.Request.Headers.Origin.ToString(),
                host = context.Request.Host.Value ?? "";
            Require(
                origin == "" || origin == "http://" + host || origin == "https://" + host,
                "Чужой origin",
                StatusCode.PermissionDenied
            );
            Require(
                context.Request.ContentType == "application/grpc-web+proto",
                "Expected application/grpc-web+proto"
            );
            using var body = new MemoryStream();
            // Enforce a bound for both content-length and chunked requests.
            byte[] buffer = new byte[8192];
            int read;
            while (
                (read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted)) != 0
            )
            {
                Require(
                    body.Length + read <= 160005,
                    "Request too large",
                    StatusCode.ResourceExhausted
                );
                body.Write(buffer, 0, read);
            }
            byte[] bytes = body.ToArray();
            Require(
                bytes.Length >= 5
                    && bytes[0] == 0
                    && BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(1, 4)) == bytes.Length - 5,
                "Invalid unary protobuf frame"
            );
            Require(routes.TryGetValue(context.Request.Path.Value!, out var route),
                "Unknown method", StatusCode.Unimplemented);
            string method = route!.Name;
            IMessage request;
            try
            {
                request = route.InputType.Parser.ParseFrom(bytes, 5, bytes.Length - 5);
            }
            catch (InvalidProtocolBufferException)
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid protobuf"));
            }
            bool cookieMode = context.Request.Headers["X-Course26-Auth"] == "cookie";
            string authorization = cookieMode
                ? await cookies.Authorize(context, method)
                : context.Request.Headers.Authorization.ToString();
            var result = await application.Invoke(
                method,
                request,
                authorization,
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                context.RequestAborted
            );
            if (cookieMode)
                cookies.Complete(context, method, result);
            response = ChatEndpoint.ToWire(result, route.OutputType);
        }
        catch (StackExchange.Redis.RedisException)
        {
            status = new(StatusCode.Unavailable, "Хранилище сессий недоступно");
        }
        catch (RpcException e)
        {
            status = e.Status;
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException)
        {
            status = new(StatusCode.ResourceExhausted, "Request too large");
        }
        context.Response.ContentType = "application/grpc-web+proto";
        context.Response.Headers.CacheControl = "no-store";
        async Task Frame(byte[] data, byte flag)
        {
            byte[] header = new byte[5];
            header[0] = flag;
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), (uint)data.Length);
            await context.Response.Body.WriteAsync(header);
            await context.Response.Body.WriteAsync(data);
        }
        if (response != null)
            await Frame(response.ToByteArray(), 0);
        await Frame(
            Encoding.ASCII.GetBytes(
                $"grpc-status: {(int)status.StatusCode}\r\ngrpc-message: "
                    + $"{Uri.EscapeDataString(status.Detail)}\r\n"
            ),
            128
        );
    }
}
