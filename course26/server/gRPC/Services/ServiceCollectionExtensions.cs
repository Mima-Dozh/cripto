using Course26.ApplicationCore;
using Course26.Configuration;
using Course26.Infrastructure;
using Course26.Server.DataAccess;
using Course26.Server.DataAccess.Migrations;
using StackExchange.Redis;

namespace Course26.Server;

public sealed record ServerOptions(
    string Host,
    int Port,
    string GrpcHost,
    int GrpcPort,
    string DataDirectory,
    string RedisConnection,
    string RedisKeyPrefix,
    bool AuthCookieSecure,
    string BrokerProducerUrl,
    string BrokerConsumerUrl
)
{
    public static ServerOptions FromConfiguration(IConfiguration configuration) =>
        new(
            configuration.Required("HOST"),
            configuration.Port("PORT"),
            configuration.Required("GRPC_HOST"),
            configuration.Port("GRPC_PORT"),
            configuration["DATA_DIR"] ?? "data",
            configuration["REDIS_CONNECTION"] ?? configuration.Address("REDIS_HOST", "REDIS_PORT"),
            configuration["REDIS_KEY_PREFIX"] ?? "course26:session:",
            bool.Parse(configuration["AUTH_COOKIE_SECURE"] ?? "false"),
            configuration["BROKER_PRODUCER_URL"] ?? configuration.HttpUrl("PRODUCER_HOST", "PRODUCER_PORT"),
            configuration["BROKER_CONSUMER_URL"] ?? configuration.HttpUrl("CONSUMER_HOST", "CONSUMER_PORT")
        );
}

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddCourse26(
        this IServiceCollection services,
        ServerOptions options
    )
    {
        services.AddSingleton(options);
        services.AddGrpc(settings => settings.MaxReceiveMessageSize = 160000);
        services.AddSingleton<IDatabaseMigrator>(_ => new SqliteMigrator());
        services.AddSingleton<Database>(provider => new Database(
            options.DataDirectory,
            provider.GetRequiredService<IDatabaseMigrator>()
        ));
        services.AddSingleton<IChatStore>(provider => provider.GetRequiredService<Database>());
        services.AddSingleton<IMessageDeliveryStore>(provider => provider.GetRequiredService<Database>());
        services.AddSingleton<IDhParameterStore>(provider => provider.GetRequiredService<Database>());
        services.AddSingleton<IMessageBroker>(_ => new RemoteMessageBroker(
            options.BrokerProducerUrl,
            options.BrokerConsumerUrl
        ));
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var configuration = ConfigurationOptions.Parse(options.RedisConnection);
            configuration.AbortOnConnectFail = false;
            configuration.BacklogPolicy = BacklogPolicy.FailFast;
            return ConnectionMultiplexer.Connect(configuration);
        });
        services.AddSingleton<ISessionStore>(provider => new RedisSessionStore(
            provider.GetRequiredService<IConnectionMultiplexer>(),
            options.RedisKeyPrefix
        ));
        services.AddSingleton<DiffieHellmanConfiguration>();
        services.AddSingleton<IServerSecurity, Security>();
        services.AddSingleton(TimeProvider.System);
        // Both transports must share sessions, room connections and receipts.
        services.AddSingleton<ChatApplication>();
        services.AddSingleton<ChatEndpoint>();
        services.AddSingleton<ChatService>();
        services.AddSingleton<IChatApplication>(provider =>
            provider.GetRequiredService<ChatApplication>()
        );
        services.AddTransient<CookieAuthentication>();
        services.AddTransient<BrowserSecurityMiddleware>();
        services.AddHostedService<DhInitialization>();
        services.AddHostedService<SessionInitialization>();
        services.AddHostedService<BrokerInitialization>();
        services.AddHostedService<MessageDeliveryWorker>();
        return services;
    }
}

// Restore room routing from SQLite. Worker availability does not block API startup.
public sealed class BrokerInitialization(IChatStore store, IMessageBroker broker) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await broker.InitializeAsync();
        foreach (var room in store.ActiveRooms())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await broker.Ensure(
                room["id"]!.GetValue<string>(),
                store.Members(room["id"]!.GetValue<string>()).Select(m => m.Login).ToArray()
            );
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

// Fail startup if Redis is unavailable; never silently fall back to local authentication state.
public sealed class SessionInitialization(ISessionStore sessions) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await sessions.InitializeAsync().WaitAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class DhInitialization(IServerSecurity security, ILogger<DhInitialization> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Preparing server Diffie-Hellman parameters; first generation may take time");
        await Task.Run(() => security.NewDhParameters, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
