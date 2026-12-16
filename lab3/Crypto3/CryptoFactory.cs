namespace Crypto3;

public sealed class CryptoFactory : ICryptoFactory
{
    public ISymmetricCipher CreateCipher(int blockSize, byte modulus) => new Rijndael(
        blockSize, modulus);

    public CipherContext CreateContext(
        int blockSize,
        byte modulus,
        byte[] key,
        CipherMode mode,
        PaddingMode padding,
        byte[] iv,
        byte[]? delta = null,
        int workers = 0) =>
        new(CreateCipher(blockSize, modulus), key, mode, padding, iv, delta, workers);
}
