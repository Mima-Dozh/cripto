namespace Crypto3;

public interface IField
{
    byte Add(byte a, byte b);

    bool Irreducible(byte modulus);

    byte[] Irreducibles();

    byte Multiply(byte a, byte b, byte modulus);

    byte Inverse(byte a, byte modulus);

    void Check(byte modulus);

    void CheckPolynomial(int polynomial);
}
