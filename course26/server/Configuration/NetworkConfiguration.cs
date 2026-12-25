using Microsoft.Extensions.Configuration;

namespace Course26.Configuration;

public static class NetworkConfiguration
{
    public static IConfigurationBuilder AddNetworkConfiguration(this IConfigurationBuilder builder)
    {
        string file = Environment.GetEnvironmentVariable("COURSE26_CONFIG")
            ?? Path.Combine(AppContext.BaseDirectory, "network.env");
        // PhysicalFileProvider excludes dotfiles such as .env. Read the explicit path directly.
        using var stream = File.OpenRead(Path.GetFullPath(file));
        using var parsed = new ConfigurationManager();
        parsed.AddIniStream(stream);
        // Copy values before disposing the stream; plain builders load providers later at Build().
        return builder.AddInMemoryCollection(parsed.AsEnumerable().ToArray()).AddEnvironmentVariables();
    }

    public static string Required(this IConfiguration configuration, string key) =>
        !string.IsNullOrWhiteSpace(configuration[key])
            ? configuration[key]!
            : throw new InvalidOperationException($"Missing network setting: {key}");

    public static int Port(this IConfiguration configuration, string key)
    {
        if (!int.TryParse(configuration.Required(key), out int port) || port is < 1 or > 65535)
            throw new InvalidOperationException($"Invalid port setting: {key}");
        return port;
    }

    public static string Address(this IConfiguration configuration, string host, string port) =>
        $"{configuration.Required(host)}:{configuration.Port(port)}";

    public static string HttpUrl(this IConfiguration configuration, string host, string port) =>
        new UriBuilder("http", configuration.Required(host), configuration.Port(port)).Uri
            .GetLeftPart(UriPartial.Authority);
}
