using System.Numerics;
namespace Crypto4;

public interface IPrimitiveRoots
{
    bool Exists(BigInteger modulus);
    bool IsRoot(BigInteger value, BigInteger modulus);
    IEnumerable<BigInteger> FindAll(BigInteger modulus);
    RootRow FindSmall(int modulus);
}
public sealed record RootRow(int Modulus, int Phi, int? Generator, int[] Roots);

public sealed class PrimitiveRoots : IPrimitiveRoots
{
    public bool Exists(BigInteger modulus)
    {
        if (modulus < 2) throw new ArgumentOutOfRangeException(nameof(modulus));
        if (modulus == 2 || modulus == 4) return true;
        if (modulus.IsEven) modulus /= 2;
        if (modulus.IsEven) return false;
        return NumberTheory.Factor(modulus).Count == 1;
    }
    public bool IsRoot(BigInteger value, BigInteger modulus)
    {
        if (!Exists(modulus) || value < 1 || value >= modulus) return false;
        var phi = NumberTheory.Totient(modulus);
        return NumberTheory.PowMod(value, phi, modulus) == 1 &&
            NumberTheory.Factor(phi).All(f => NumberTheory.PowMod(value, phi / f.Prime, modulus) != 1);
    }
    public IEnumerable<BigInteger> FindAll(BigInteger modulus)
    {
        // Validate immediately, even before enumeration starts.
        if (modulus < 2) throw new ArgumentOutOfRangeException(nameof(modulus));
        if (modulus <= 100000) return FindSmall((int)modulus).Roots.Select(x => new BigInteger(x));
        return EnumerateLarge(modulus);
    }
    IEnumerable<BigInteger> EnumerateLarge(BigInteger modulus)
    {
        if (!Exists(modulus)) yield break;
        var phi = NumberTheory.Totient(modulus);
        var factors = NumberTheory.Factor(phi);
        BigInteger generator = 1;
        while (NumberTheory.PowMod(generator, phi, modulus) != 1 || factors.Any(f => NumberTheory.PowMod(generator, phi / f.Prime, modulus) == 1)) generator++;
        BigInteger current = 1;
        for (BigInteger exponent = 0; exponent < phi; exponent++)
        {
            if (NumberTheory.Gcd(exponent, phi) == 1) yield return current;
            current = current * generator % modulus;
        }
    }
    public RootRow FindSmall(int modulus)
    {
        if (modulus < 2) throw new ArgumentOutOfRangeException(nameof(modulus));
        int phi = (int)NumberTheory.Totient(modulus);
        if (!Exists(modulus)) return new(modulus, phi, null, []);
        var factors = NumberTheory.Factor(phi).Select(f => (int)f.Prime).ToArray();
        int generator = 1;
        while (NumberTheory.PowMod(generator, phi, modulus) != 1 || factors.Any(p => NumberTheory.PowMod(generator, phi / p, modulus) == 1)) generator++;
        // Sieve the non-coprime exponents once, instead of computing a GCD for every power.
        var excluded = new bool[phi];
        foreach (int p in factors)
            for (long exponent = 0; exponent < phi; exponent += p) excluded[(int)exponent] = true;
        int count = (int)NumberTheory.Totient(phi), index = 0;
        var roots = new int[count];
        long current = 1;
        for (int exponent = 0; exponent < phi; exponent++)
        {
            if (!excluded[exponent]) roots[index++] = (int)current;
            current = current * generator % modulus;
        }
        if (index != count) throw new InvalidOperationException("Root count does not match phi(phi(n))");
        return new(modulus, phi, generator, roots);
    }
}
