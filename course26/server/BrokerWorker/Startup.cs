using Course26.Configuration;
using Course26.Infrastructure;
using Microsoft.AspNetCore.Server.Kestrel.Core;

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
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.ConfigureEndpointDefaults(endpoint => endpoint.Protocols = HttpProtocols.Http2);
            options.Limits.MaxRequestBodySize = 200000;
        });
        builder.Services.AddGrpc(options => options.MaxReceiveMessageSize = 200000);
        builder.Services.AddSingleton(new BrokerRole(writes));
        builder.Services.AddSingleton(_ => new RabbitMessageBroker(uri));
        await using var app = builder.Build();
        app.MapGrpcService<BrokerService>();
        await app.RunAsync();
    }
}
