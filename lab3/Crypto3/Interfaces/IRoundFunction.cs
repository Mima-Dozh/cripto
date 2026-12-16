namespace Crypto3;

public interface IRoundFunction
{
    byte[] Transform(byte[] block, byte[] key);
}
