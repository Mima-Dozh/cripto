using Course26.ApplicationCore;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Security;
using BigInteger = Org.BouncyCastle.Math.BigInteger;

namespace Course26.Infrastructure;

public sealed class DiffieHellmanConfiguration(IDhParameterStore store)
{
    readonly Lazy<DhParameters> parameters = new(() => LoadOrGenerate(store));

    public DhParameters Parameters => parameters.Value;

    // Only rooms created before dynamic parameters keep their original group.
    public static DhParameters LegacyParameters { get; } = new(
        DHStandardGroups.rfc3526_2048.P.ToString(16), "02"
    );

    static DhParameters LoadOrGenerate(IDhParameterStore store)
    {
        var stored = store.GetDhParameters();
        if (stored != null)
            return Validate(stored);

        var generator = new DHParametersGenerator();
        generator.Init(2048, 128, new SecureRandom());
        var generated = generator.GenerateParameters();
        var result = new DhParameters(generated.P.ToString(16), generated.G.ToString(16));
        // A concurrent server may have persisted its group while we generated ours.
        return Validate(store.GetOrAddDhParameters(result));
    }

    static DhParameters Validate(DhParameters result)
    {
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
