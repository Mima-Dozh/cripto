namespace Crypto3;

public interface ICryptoFactory
{
    ISymmetricCipher CreateCipher(int blockSize, byte modulus);

    CipherContext CreateContext(
        int blockSize,
        byte modulus,
        byte[] key,
        CipherMode mode,
        PaddingMode padding,
        byte[] iv,
        byte[]? delta = null,
        int workers = 0);
}
