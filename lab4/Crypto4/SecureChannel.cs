using System.Text;
using Crypto3;
namespace Crypto4;

public sealed record CipherSuite(string Name, int BlockBytes, int KeyBytes)
{
    public static CipherSuite Parse(string value) => value switch
    {
        "DES" => new(value, 8, 8),
        "Rijndael128" => new(value, 16, 16),
        "Rijndael192" => new(value, 24, 24),
        "Rijndael256" => new(value, 32, 32),
        _ => throw new ArgumentException("Expected DES, Rijndael128, Rijndael192 or Rijndael256")
    };
    public ISymmetricCipher CreateCipher(byte[] key)
    {
        ISymmetricCipher cipher = Name == "DES" ? new Des() : new Rijndael(BlockBytes);
        cipher.SetKey(key); return cipher;
    }
}
public sealed record EncryptedRecord(string Iv, string Ciphertext, string Tag);
public sealed class SecureChannel
{
    readonly CipherSuite suite;
    readonly IEntropy entropy;
    readonly byte[] key, authenticationKey;
    readonly ISymmetricCipher cipher;
    public string KeyFingerprint => Convert.ToHexString(Sha256.Hash(key).AsSpan(0, 16));
    public SecureChannel(CipherSuite suite, byte[] sharedSecret, byte[] transcript, IEntropy entropy)
    {
        this.suite = suite; this.entropy = entropy;
        byte[] material = Sha256.Hkdf(sharedSecret, Sha256.Hash(transcript), Encoding.UTF8.GetBytes("lab4-v1/" + suite.Name), suite.KeyBytes + 32);
        key = material[..suite.KeyBytes];
        if (suite.Name == "DES") key = Des.WithOddParity(key);
        authenticationKey = material[suite.KeyBytes..];
        cipher = suite.CreateCipher(key);
    }
    public byte[] Finished(string role, byte[] transcript) => Sha256.Hmac(authenticationKey, [.. Encoding.UTF8.GetBytes(role + "/finished/"), .. transcript]);
    public EncryptedRecord Seal(byte[] input, string direction)
    {
        int block = suite.BlockBytes, padding = block - input.Length % block;
        byte[] data = new byte[checked(input.Length + padding)]; input.CopyTo(data, 0); data.AsSpan(input.Length).Fill((byte)padding);
        byte[] iv = entropy.Bytes(block), feedback = iv, output = new byte[data.Length];
        for (int offset = 0; offset < data.Length; offset += block)
        {
            feedback = cipher.EncryptBlock(RijndaelRoundFunction.Xor(data[offset..(offset + block)], feedback));
            feedback.CopyTo(output, offset);
        }
        return new(Convert.ToHexString(iv), Convert.ToHexString(output), Convert.ToHexString(Tag(direction, iv, output)));
    }
    byte[] Tag(string direction, byte[] iv, byte[] ciphertext) => Sha256.Hmac(authenticationKey, [.. Encoding.UTF8.GetBytes(direction + "/record/"), .. iv, .. ciphertext]);
    public byte[] Open(EncryptedRecord record, string direction)
    {
        byte[] iv = Convert.FromHexString(record.Iv), ciphertext = Convert.FromHexString(record.Ciphertext), tag = Convert.FromHexString(record.Tag);
        int block = suite.BlockBytes;
        if (iv.Length != block || ciphertext.Length == 0 || ciphertext.Length % block != 0 || !Sha256.Equal(Tag(direction, iv, ciphertext), tag))
            throw new ArgumentException("Invalid authenticated record");
        byte[] output = new byte[ciphertext.Length], feedback = iv;
        for (int offset = 0; offset < output.Length; offset += block)
        {
            var current = ciphertext[offset..(offset + block)];
            // Rijndael decrypts in place; preserve ciphertext for the next CBC block.
            RijndaelRoundFunction.Xor(cipher.DecryptBlock(current.ToArray()), feedback).CopyTo(output, offset);
            feedback = current;
        }
        int padding = output[^1];
        if (padding < 1 || padding > block || output.AsSpan(output.Length - padding).ContainsAnyExcept((byte)padding)) throw new ArgumentException("Invalid PKCS7 padding");
        return output[..^padding];
    }
}
