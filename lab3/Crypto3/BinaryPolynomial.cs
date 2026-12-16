using System.Numerics;

namespace Crypto3;


public sealed class BinaryPolynomial : IBinaryPolynomial
{
    public static BigInteger Parse(string binary)
    {
        if (binary.Length == 0 || binary.Any(c => c != '0' && c != '1'))
            throw new ArgumentException("Expected binary coefficients");
        BigInteger value = 0;
        foreach (char c in binary)
            value = (value << 1) | (c - '0');
        return value;
    }

    public static string Format(BigInteger value)
    {
        if (value < 0)
            throw new ArgumentException("Negative polynomial");
        if (value == 0)
            return "0";
        var result = new System.Text.StringBuilder();
        for (; value > 0; value >>= 1)
        {
            if (value.IsEven)
                result.Append('0');
            else
                result.Append('1');
        }
        return new string(result.ToString().Reverse().ToArray());
    }

    static (BigInteger Quotient, BigInteger Remainder) Divide(BigInteger p, BigInteger q)
    {
        BigInteger result = 0;
        while (p > 0 && p.GetBitLength() >= q.GetBitLength())
        {
            int shift = checked((int)(p.GetBitLength() - q.GetBitLength()));
            result |= BigInteger.One << shift;
            p ^= q << shift;
        }
        return (result, p);
    }

    static int ExtractFactor(ref BigInteger polynomial, BigInteger divisor)
    {
        int count = 0;
        while (true)
        {
            var division = Divide(polynomial, divisor);
            if (division.Remainder != 0)
                return count;
            polynomial = division.Quotient;
            count++;
        }
    }

    public IReadOnlyList<(BigInteger Polynomial, int Count)> Factor(BigInteger p)
    {
        if (p <= 0)
            throw new ArgumentException("Polynomial must be positive");

        var result = new List<(BigInteger, int)>();
        for (BigInteger q = 2; q.GetBitLength() - 1 <= (p.GetBitLength() - 1) / 2; q++)
        {
            int count = ExtractFactor(ref p, q);
            if (count > 0)
                result.Add((q, count));
        }

        if (p > 1)
            result.Add((p, 1));
        return result;
    }
}
