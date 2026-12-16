namespace Crypto3;


public sealed class GaloisField256 : IField
{
    public byte Add(byte a, byte b) => (byte)(a ^ b);

    public bool Irreducible(byte modulus)
    {
        for (int q = 2; q < 32; q++)
        {
            if (SmallRemainder(256 | modulus, q) == 0)
                return false;
        }
        return true;
    }

    static int PolynomialDegree(int polynomial)
    {
        int degree = -1;
        while (polynomial > 0)
        {
            polynomial >>= 1;
            degree++;
        }
        return degree;
    }

    static int SmallRemainder(int p, int q)
    {
        int divisorDegree = PolynomialDegree(q);
        int remainderDegree = PolynomialDegree(p);
        while (p != 0 && remainderDegree >= divisorDegree)
        {
            p ^= q << (remainderDegree - divisorDegree);
            remainderDegree = PolynomialDegree(p);
        }
        return p;
    }

    public byte[] Irreducibles() =>
        Enumerable.Range(0, 256).Select(x => (byte)x).Where(Irreducible).ToArray();

    internal static byte MultiplyUnchecked(byte a, byte b, byte modulus)
    {
        byte result = 0;
        for (int i = 0; i < 8; i++)
        {
            if ((b & 1) != 0)
                result ^= a;
            int shifted = a << 1;
            if ((shifted & 256) != 0)
                shifted ^= 256 | modulus;
            a = (byte)shifted;
            b >>= 1;
        }
        return result;
    }

    public byte Multiply(byte a, byte b, byte modulus)
    {
        Check(modulus);
        return MultiplyUnchecked(a, b, modulus);
    }

    public byte Inverse(byte a, byte modulus)
    {
        Check(modulus);
        if (a == 0)
            throw new ArgumentException("Zero has no multiplicative inverse");

        byte result = 1;
        for (int n = 254; n != 0; n >>= 1)
        {
            if ((n & 1) != 0)
                result = MultiplyUnchecked(result, a, modulus);
            a = MultiplyUnchecked(a, a, modulus);
        }
        return result;
    }

    public void Check(byte modulus)
    {
        if (!Irreducible(modulus))
            throw new ArgumentException("Reducible degree-8 modulus", nameof(modulus));
    }

    public void CheckPolynomial(int polynomial)
    {
        if (PolynomialDegree(polynomial) != 8)
            throw new ArgumentException("Polynomial degree must be exactly 8", nameof(polynomial));
        if (!Irreducible((byte)polynomial))
            throw new ArgumentException("Reducible degree-8 modulus", nameof(polynomial));
    }
}
