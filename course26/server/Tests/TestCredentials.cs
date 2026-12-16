using System.Text;
using Org.BouncyCastle.Crypto.Generators;

static class TestCredentials
{
    public static string PasswordHash(string password, string salt) =>
        Convert.ToHexStringLower(
            SCrypt.Generate(
                Encoding.UTF8.GetBytes(password),
                Encoding.UTF8.GetBytes(salt),
                16384,
                8,
                1,
                64
            )
        );
}
