using Course26.ApplicationCore;
using StackExchange.Redis;

namespace Course26.Infrastructure;

public sealed class RedisSessionStore(
    IConnectionMultiplexer connection,
    string keyPrefix = "course26:session:"
) : ISessionStore
{
    readonly IDatabase database = connection.GetDatabase();

    public async Task InitializeAsync() => await database.PingAsync();

    public async Task CreateAsync(string tokenHash, string user, TimeSpan lifetime)
    {
        ArgumentException.ThrowIfNullOrEmpty(tokenHash);
        ArgumentException.ThrowIfNullOrEmpty(user);
        if (lifetime <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(lifetime));
        // SET with expiry is atomic. Reading a session never renews its lifetime.
        if (!await database.StringSetAsync(keyPrefix + tokenHash, user, lifetime, When.NotExists))
            throw new InvalidOperationException("Session token already exists");
    }

    public async Task<string?> GetUserAsync(string tokenHash)
    {
        if (string.IsNullOrEmpty(tokenHash))
            return null;
        var value = await database.StringGetAsync(keyPrefix + tokenHash);
        return value.IsNull ? null : value.ToString();
    }

    public async Task RemoveAsync(string tokenHash)
    {
        if (!string.IsNullOrEmpty(tokenHash))
            await database.KeyDeleteAsync(keyPrefix + tokenHash);
    }
}
