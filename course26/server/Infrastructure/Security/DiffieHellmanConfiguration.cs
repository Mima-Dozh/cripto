using System.Text.Json;
using Course26.ApplicationCore;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Security;
using BigInteger = Org.BouncyCastle.Math.BigInteger;

namespace Course26.Infrastructure;

public sealed class DiffieHellmanConfiguration(string directory)
{
    readonly Lazy<DhParameters> parameters = new(() => LoadOrGenerate(directory));

    public DhParameters Parameters => parameters.Value;

    // Only rooms created before dynamic parameters keep their original group.
    public static DhParameters LegacyParameters { get; } = new(
        DHStandardGroups.rfc3526_2048.P.ToString(16), "02"
    );

    static DhParameters LoadOrGenerate(string directory)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "dh-parameters.json");
        if (File.Exists(path))
            return Read(path);

        var generator = new DHParametersGenerator();
        generator.Init(2048, 128, new SecureRandom());
        var generated = generator.GenerateParameters();
        var result = new DhParameters(generated.P.ToString(16), generated.G.ToString(16));
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(result));
            try
            {
                File.Move(temporary, path, overwrite: false);
            }
            catch (IOException) when (File.Exists(path))
            {
                return Read(path);
            }
            return result;
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    static DhParameters Read(string path)
    {
        var result = JsonSerializer.Deserialize<DhParameters>(File.ReadAllText(path))
            ?? throw new InvalidOperationException("Invalid DH parameters file");
        if (result.ModulusHex == null || result.GeneratorHex == null
            || !System.Text.RegularExpressions.Regex.IsMatch(result.ModulusHex, "\\A[0-9a-fA-F]{512}\\z")
            || !System.Text.RegularExpressions.Regex.IsMatch(result.GeneratorHex, "\\A[0-9a-fA-F]{1,512}\\z"))
            throw new InvalidOperationException("Invalid DH parameter encoding");
        var p = new BigInteger(result.ModulusHex, 16);
        var q = p.Subtract(BigInteger.One).ShiftRight(1);
        var g = new BigInteger(result.GeneratorHex, 16);
        if (p.BitLength != 2048 || !p.IsProbablePrime(128) || !q.IsProbablePrime(128)
            || g.CompareTo(BigInteger.Two) < 0 || g.CompareTo(p.Subtract(BigInteger.Two)) > 0
            || !g.ModPow(q, p).Equals(BigInteger.One))
            throw new InvalidOperationException("Invalid DH group");
        return result;
    }
}
