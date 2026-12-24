using Course26.Infrastructure;
using StackExchange.Redis;

static class RedisChecks
{
    static void Check(bool value, string message)
    {
        if (!value)
            throw new Exception(message);
    }

    public static async Task Run(string configuration)
    {
        string prefix = "course26:test:" + Guid.NewGuid().ToString("N") + ":session:";
        string token = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        string expired = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        using var connection = await ConnectionMultiplexer.ConnectAsync(configuration);
        var database = connection.GetDatabase();
        try
        {
            var store = new RedisSessionStore(connection, prefix);
            await store.InitializeAsync();
            Check(await store.GetUserAsync(token) == null, "Unknown session accepted");
            await store.CreateAsync(token, "alice", TimeSpan.FromHours(12));
            var ttl = await database.KeyTimeToLiveAsync(prefix + token);
            Check(
                ttl > TimeSpan.FromHours(11) && ttl <= TimeSpan.FromHours(12),
                "Session lacks a bounded 12-hour TTL"
            );
            Check(
                await database.StringGetAsync(prefix + token) == "alice",
                "Unexpected session value"
            );
            Check(await store.GetUserAsync(token) == "alice", "Session missing");
            try
            {
                await store.CreateAsync(token, "mallory", TimeSpan.FromHours(24));
                throw new Exception("Existing token overwritten");
            }
            catch (InvalidOperationException) { }
            Check(await store.GetUserAsync(token) == "alice", "Collision changed session owner");
            using (var secondConnection = await ConnectionMultiplexer.ConnectAsync(configuration))
            {
                var restarted = new RedisSessionStore(secondConnection, prefix);
                Check(
                    await restarted.GetUserAsync(token) == "alice",
                    "Session does not survive application reconnection"
                );
                Check(
                    await new RedisSessionStore(secondConnection, prefix + "other:").GetUserAsync(
                        token
                    ) == null,
                    "Namespace isolation failed"
                );
                await restarted.RemoveAsync(token);
                Check(
                    await store.GetUserAsync(token) == null,
                    "Logout is not visible to other connections"
                );
            }
            await store.RemoveAsync(token); // Idempotent logout.
            await store.CreateAsync(expired, "bobby", TimeSpan.FromMilliseconds(500));
            var before = await database.KeyTimeToLiveAsync(prefix + expired);
            await Task.Delay(100);
            Check(await store.GetUserAsync(expired) == "bobby", "Session expired too early");
            var after = await database.KeyTimeToLiveAsync(prefix + expired);
            Check(after < before, "Reading the session renewed its TTL");
            for (int i = 0; i < 30 && await store.GetUserAsync(expired) != null; i++)
                await Task.Delay(100);
            Check(await store.GetUserAsync(expired) == null, "Expired session accepted");
            Check(!await database.KeyExistsAsync(prefix + expired), "Expired Redis key retained");
            await connection.CloseAsync();
            try
            {
                await store.GetUserAsync(token);
                throw new Exception("Disconnected Redis silently accepted a session lookup");
            }
            catch (Exception e) when (e is RedisException or ObjectDisposedException) { }
            Console.WriteLine(
                "Redis: TTL, no sliding expiration, atomic creation, "
                    + "reconnection, namespace isolation, logout and fail-closed "
                    + "lookup: OK"
            );
        }
        finally
        {
            // Only delete this test's exact keys, never flush shared Redis.
            using var cleanup = await ConnectionMultiplexer.ConnectAsync(configuration);
            await cleanup.GetDatabase().KeyDeleteAsync([prefix + token, prefix + expired]);
        }
    }
}
