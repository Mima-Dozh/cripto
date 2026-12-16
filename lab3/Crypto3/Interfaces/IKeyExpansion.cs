namespace Crypto3;

public interface IKeyExpansion
{
    byte[][] Expand(byte[] key);
}
