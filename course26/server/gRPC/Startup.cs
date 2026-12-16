using System.Net;
using Course26.Configuration;
using Course26.Server.DataAccess;
using Course26.Server.DataAccess.Migrations;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Course26.Server;

public sealed class Startup(IConfiguration configuration)
{
    readonly ServerOptions options = ServerOptions.FromConfiguration(configuration);

    public static async Task RunAsync(string[] args)
    {
        // Maintenance mode has no web host, listeners or broker dependency.
        if (args is ["--migrate"])
        {
            string directory = Environment.GetEnvironmentVariable("DATA_DIR") ?? "data";
            using var database = new Database(directory, new SqliteMigrator());
            string databasePath = Path.GetFullPath(Path.Combine(directory, "server.sqlite"));
            Console.WriteLine($"SQLite migrations applied: {databasePath}");
            return;
        }

        var builder = WebApplication.CreateBuilder(args);
        builder.Configuration.AddNetworkConfiguration().AddCommandLine(args);
        var startup = new Startup(builder.Configuration);
        builder.Host.UseDefaultServiceProvider(settings =>
        {
            settings.ValidateScopes = true;
            settings.ValidateOnBuild = true;
        });
        builder.WebHost.ConfigureKestrel(startup.ConfigureKestrel);
        startup.ConfigureServices(builder.Services);

        await using var app = builder.Build();
        startup.Configure(app);
        await app.RunAsync();
    }

    public void ConfigureServices(IServiceCollection services) => services.AddCourse26(options);

    public void Configure(WebApplication app)
    {
        app.UseMiddleware<BrowserSecurityMiddleware>();
        app.UseRouting();
        app.UseGrpcWeb(new GrpcWebOptions { DefaultEnabled = true });
        app.MapGet("/healthz", () => Results.Text("ok\n"));
        app.MapGrpcService<ChatService>();
        app.MapGrpcService<AuthService>();
        app.MapGrpcService<KeyExchangeService>();
        app.MapGrpcService<AccountService>();
        app.MapGrpcService<ContactsService>();
        app.MapGrpcService<RoomsService>();
    }

    void ConfigureKestrel(KestrelServerOptions kestrel)
    {
        kestrel.Limits.MaxRequestBodySize = 160005;
        kestrel.Listen(IPAddress.Parse(options.Host), options.Port, listen =>
            listen.Protocols = HttpProtocols.Http1
        );
        kestrel.Listen(IPAddress.Parse(options.GrpcHost), options.GrpcPort, listen =>
            listen.Protocols = HttpProtocols.Http2
        );
    }
}
