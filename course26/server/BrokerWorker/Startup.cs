using Course26.ApplicationCore;
using Course26.Configuration;
using Course26.Infrastructure;

namespace Course26.BrokerWorker;

public static class Startup
{
    public static async Task RunAsync(string[] args)
    {
        if (args.Length != 1 || args[0] is not ("producer" or "consumer"))
            throw new ArgumentException("Usage: Course26.BrokerWorker producer|consumer");
        bool writes = args[0] == "producer";
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [], ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.AddNetworkConfiguration();
        string uri = builder.Configuration["RABBITMQ_URI"]
            ?? "amqp://" + builder.Configuration.Address("RABBITMQ_HOST", "RABBITMQ_PORT");
        string url = builder.Configuration["BROKER_WORKER_URL"] ?? builder.Configuration.HttpUrl(
            writes ? "PRODUCER_HOST" : "CONSUMER_HOST", writes ? "PRODUCER_PORT" : "CONSUMER_PORT");
        builder.WebHost.UseUrls(url);
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 200000);
        builder.Services.AddSingleton(_ => new RabbitMessageBroker(uri));
        await using var app = builder.Build();
        Configure(app, writes);
        await app.RunAsync();
    }

    static void Configure(WebApplication app, bool writes)
    {
        app.Use(async (context, next) =>
        {
            try { await next(context); }
            catch (ChatException e)
            {
                context.Response.StatusCode = 409;
                await context.Response.WriteAsJsonAsync(new BrokerWorkerError((int)e.Code, e.Message, true));
            }
            catch (BrokerException e)
            {
                context.Response.StatusCode = e.Code;
                await context.Response.WriteAsJsonAsync(new BrokerWorkerError(e.Code, e.Message));
            }
            catch (Exception e) when (e is RabbitMQ.Client.Exceptions.RabbitMQClientException or TimeoutException or IOException)
            {
                context.Response.StatusCode = 503;
                await context.Response.WriteAsJsonAsync(new BrokerWorkerError(503, "RabbitMQ недоступен"));
            }
        });
        app.MapGet("/healthz", () => Results.Text("ok\n"));
        if (writes)
        {
            app.MapPost("/send", async (BrokerWorkerRequest request, RabbitMessageBroker broker) =>
            {
                ValidateRoom(request);
                if (request.Fragment == null) throw new BrokerException(400, "Не указан фрагмент");
                await broker.Ensure(request.Room, Members(request));
                await broker.Send(request.Room, request.User, request.Fragment);
                return true;
            });
        }
        else
        {
            app.MapPost("/receive", async (BrokerWorkerRequest request, RabbitMessageBroker broker) =>
            {
                ValidateRoom(request);
                await broker.Ensure(request.Room, Members(request));
                return await broker.Receive(request.Room, request.User);
            });
            app.MapPost("/ack", async (BrokerWorkerRequest request, RabbitMessageBroker broker) =>
            {
                await broker.Ack(request.Reply);
                return true;
            });
            app.MapPost("/discard", async (BrokerWorkerRequest request, RabbitMessageBroker broker) =>
            {
                ValidateRoom(request);
                if (request.Delivered is not { } fragment || fragment.Room != request.Room
                    || fragment.Recipient != request.User || !Members(request).Contains(fragment.Sender)
                    || fragment.Sender == fragment.Recipient || string.IsNullOrEmpty(fragment.MessageId))
                    throw new BrokerException(400, "Неверный идентификатор доставленного блока");
                await broker.Ensure(request.Room, Members(request));
                await broker.Discard(fragment);
                return true;
            });
            app.MapPost("/nack", (BrokerWorkerRequest request, RabbitMessageBroker broker) =>
            {
                broker.Nack(request.Reply);
                return true;
            });
        }
        app.MapPost("/remove", async (BrokerWorkerRequest request, RabbitMessageBroker broker) =>
        {
            await broker.Remove(request.Room, Members(request));
            return true;
        });
    }

    static string[] Members(BrokerWorkerRequest request) => request.Members ?? [];
    static void ValidateRoom(BrokerWorkerRequest request)
    {
        var members = Members(request);
        if (string.IsNullOrEmpty(request.Room) || members.Length != 2
            || members.Any(string.IsNullOrEmpty) || members.Distinct().Count() != 2
            || !members.Contains(request.User))
            throw new BrokerException(400, "Неверная комната или получатель");
    }
}
