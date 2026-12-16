using System.Numerics;
namespace Crypto4;

public sealed class DhGroup
{
    // Published safe prime from RFC 3526, section 3. Only the parameter is reused.
    // Our generator has order p-1, unlike RFC group14's subgroup generator 2.
    public static BigInteger PublishedPrime { get; } = new(Convert.FromHexString("FFFFFFFFFFFFFFFFC90FDAA22168C234C4C6628B80DC1CD129024E088A67CC74020BBEA63B139B22514A08798E3404DDEF9519B3CD3A431B302B0A6DF25F14374FE1356D6D51C245E485B576625E7EC6F44C42E9A637ED6B0BFF5CB6F406B7EDEE386BFB5A899FA5AE9F24117C4B1FE649286651ECE45B3DC2007CB8A163BF0598DA48361C55D39A69163FA8FD24CF5F83655D23DCA3AD961C62F356208552BB9ED529077096966D670C354E4ABC9804F1746C08CA18217C32905E462E36CE3BE39E772C180E86039B2783A2EC07A28FB5C55DF06F4C52C9DE2BCBF6955817183995497CEA956AE515D2261898FA051015728E5A8AACAA68FFFFFFFFFFFFFFFF"), true, true);
    public BigInteger P => PublishedPrime;
    public BigInteger Q => (P - 1) / 2;
    readonly Lazy<BigInteger> generator = new(() =>
    {
        var p = PublishedPrime;
        for (BigInteger g = 2; ; g++)
            if (NumberTheory.PowMod(g, 2, p) != 1 && NumberTheory.PowMod(g, (p - 1) / 2, p) != 1) return g;
    });
    public BigInteger Generator => generator.Value;
    public int Width => checked((int)((P.GetBitLength() + 7) / 8));
    public void ValidatePublic(BigInteger value)
    {
        if (value < 2 || value > P - 2 || NumberTheory.PowMod(value, Q, P) != P - 1)
            throw new ArgumentException("Public DH value must have order p-1 in the configured group");
    }
    public byte[] Encode(BigInteger value)
    {
        if (value < 0 || value >= P) throw new ArgumentOutOfRangeException(nameof(value));
        byte[] raw = value.ToByteArray(true, true), result = new byte[Width];
        raw.CopyTo(result, Width - raw.Length); return result;
    }
    public BigInteger Decode(string hex)
    {
        if (hex.Length != Width * 2) throw new ArgumentException("Invalid DH public-value length");
        var value = new BigInteger(Convert.FromHexString(hex), true, true);
        ValidatePublic(value); return value;
    }
}
public interface IDiffieHellman { DhParticipant CreateParticipant(); DhGroup Group { get; } }
public sealed class DiffieHellman(DhGroup group, IEntropy entropy) : IDiffieHellman
{
    public DhGroup Group => group;
    public DhParticipant CreateParticipant()
    {
        // Uniform rejection sampling among odd exponents in [3,q-1].
        // An odd exponent below prime q is coprime with p-1=2q.
        BigInteger secret;
        do { secret = new BigInteger(entropy.Bytes(group.Width), true, true); }
        while (secret < 3 || secret >= group.Q || secret.IsEven);
        return new(group, secret);
    }
}
public sealed class DhParticipant
{
    readonly DhGroup group;
    readonly BigInteger secret;
    public BigInteger PublicValue { get; }
    public DhParticipant(DhGroup group, BigInteger secret)
    {
        if (secret < 3 || secret >= group.Q || secret.IsEven) throw new ArgumentException("Secret must be odd and in [3,q-1]");
        this.group = group; this.secret = secret;
        PublicValue = NumberTheory.PowMod(group.Generator, secret, group.P);
    }
    public byte[] Agree(BigInteger remotePublic)
    {
        group.ValidatePublic(remotePublic);
        return group.Encode(NumberTheory.PowMod(remotePublic, secret, group.P));
    }
}
