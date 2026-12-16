using System.Numerics;
namespace Crypto4;

public static class NumberTheory
{
    public static BigInteger Gcd(BigInteger a, BigInteger b)
    {
        a = BigInteger.Abs(a); b = BigInteger.Abs(b);
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }
    public static BigInteger PowMod(BigInteger value, BigInteger exponent, BigInteger modulus)
    {
        if (modulus < 2 || exponent < 0) throw new ArgumentOutOfRangeException(nameof(modulus), "Modulus >= 2 and exponent >= 0 required");
        value = (value % modulus + modulus) % modulus;
        BigInteger result = 1;
        for (; exponent > 0; exponent >>= 1)
        {
            if (!exponent.IsEven) result = result * value % modulus;
            value = value * value % modulus;
        }
        return result;
    }
    public static long PowMod(long value, int exponent, int modulus)
    {
        if (modulus < 2 || exponent < 0) throw new ArgumentOutOfRangeException(nameof(modulus));
        value = (value % modulus + modulus) % modulus;
        long result = 1;
        for (; exponent > 0; exponent >>= 1)
        {
            if ((exponent & 1) != 0) result = result * value % modulus;
            value = value * value % modulus;
        }
        return result;
    }
    public static IReadOnlyList<(BigInteger Prime, int Exponent)> Factor(BigInteger value)
    {
        if (value < 1) throw new ArgumentOutOfRangeException(nameof(value));
        var result = new List<(BigInteger, int)>();
        for (BigInteger divisor = 2; divisor * divisor <= value; divisor = divisor == 2 ? 3 : divisor + 2)
        {
            int count = 0;
            while (value % divisor == 0) { count++; value /= divisor; }
            if (count != 0) result.Add((divisor, count));
        }
        if (value > 1) result.Add((value, 1));
        return result;
    }
    public static BigInteger Totient(BigInteger value)
    {
        BigInteger result = value;
        foreach (var (prime, _) in Factor(value)) result = result / prime * (prime - 1);
        return result;
    }
}
