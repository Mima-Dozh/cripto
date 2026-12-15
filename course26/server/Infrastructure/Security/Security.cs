using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Course26.ApplicationCore;
using Org.BouncyCastle.Crypto.Generators;
using static Course26.ApplicationCore.Validation;

namespace Course26.Infrastructure;

public sealed class Security(DiffieHellmanConfiguration dh) : IServerSecurity
{
    public string RandomId(int bytes = 16) =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(bytes));

    public string Digest(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public string Password(string password, string salt) =>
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

    public Security() : this(new DiffieHellmanConfiguration("data")) { }

    public DhParameters NewDhParameters => dh.Parameters;
    public DhParameters LegacyDhParameters => DiffieHellmanConfiguration.LegacyParameters;

    static BigInteger ModPow(BigInteger value, BigInteger exponent, BigInteger modulus)
    {
        BigInteger result = 1;
        for (; exponent > 0; exponent >>= 1)
        {
            if (!exponent.IsEven)
                result = result * value % modulus;
            value = value * value % modulus;
        }
        return result;
    }

    public void PublicValid(string value, string modulusHex)
    {
        Require(Matches(value, "[a-fA-F0-9]{512}"), "Неверный публичный DH-ключ");
        var modulus = new BigInteger(Convert.FromHexString(modulusHex), true, true);
        var y = new BigInteger(Convert.FromHexString(value), true, true);
        Require(
            y >= 2 && y <= modulus - 2 && ModPow(y, (modulus - 1) / 2, modulus) == 1,
            "DH-ключ не принадлежит подгруппе"
        );
    }
}
