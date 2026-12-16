namespace Crypto4;
public interface IEntropy { byte[] Bytes(int count); }
public sealed class SystemEntropy : IEntropy
{
    // OS entropy only; no hash, DH or block cipher implementation is called from this namespace.
    public byte[] Bytes(int count) => System.Security.Cryptography.RandomNumberGenerator.GetBytes(count);
}
