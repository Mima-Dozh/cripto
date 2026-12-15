namespace Course26.ApplicationCore;

// Keys are SHA-256 digests of bearer tokens, never the original credentials.
public interface ISessionStore
{
    Task InitializeAsync();
    Task CreateAsync(string tokenHash, string user, TimeSpan lifetime);
    Task<string?> GetUserAsync(string tokenHash);
    Task RemoveAsync(string tokenHash);
}
