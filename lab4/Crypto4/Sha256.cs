using System.Buffers.Binary;
namespace Crypto4;

// SHA-256 compression, padding and HMAC are implemented here, not delegated to a crypto API.
public static class Sha256
{
    static readonly uint[] K = [
        0x428a2f98,0x71374491,0xb5c0fbcf,0xe9b5dba5,0x3956c25b,0x59f111f1,0x923f82a4,0xab1c5ed5,
        0xd807aa98,0x12835b01,0x243185be,0x550c7dc3,0x72be5d74,0x80deb1fe,0x9bdc06a7,0xc19bf174,
        0xe49b69c1,0xefbe4786,0x0fc19dc6,0x240ca1cc,0x2de92c6f,0x4a7484aa,0x5cb0a9dc,0x76f988da,
        0x983e5152,0xa831c66d,0xb00327c8,0xbf597fc7,0xc6e00bf3,0xd5a79147,0x06ca6351,0x14292967,
        0x27b70a85,0x2e1b2138,0x4d2c6dfc,0x53380d13,0x650a7354,0x766a0abb,0x81c2c92e,0x92722c85,
        0xa2bfe8a1,0xa81a664b,0xc24b8b70,0xc76c51a3,0xd192e819,0xd6990624,0xf40e3585,0x106aa070,
        0x19a4c116,0x1e376c08,0x2748774c,0x34b0bcb5,0x391c0cb3,0x4ed8aa4a,0x5b9cca4f,0x682e6ff3,
        0x748f82ee,0x78a5636f,0x84c87814,0x8cc70208,0x90befffa,0xa4506ceb,0xbef9a3f7,0xc67178f2];
    static uint Rotate(uint value, int n) => (value >> n) | (value << (32 - n));
    public static byte[] Hash(ReadOnlySpan<byte> input)
    {
        int size = checked(((input.Length + 9 + 63) / 64) * 64);
        byte[] padded = new byte[size]; input.CopyTo(padded); padded[input.Length] = 0x80;
        BinaryPrimitives.WriteUInt64BigEndian(padded.AsSpan(size - 8), (ulong)input.Length * 8);
        uint[] h = [0x6a09e667,0xbb67ae85,0x3c6ef372,0xa54ff53a,0x510e527f,0x9b05688c,0x1f83d9ab,0x5be0cd19];
        Span<uint> w = stackalloc uint[64];
        unchecked
        {
            for (int offset = 0; offset < size; offset += 64)
            {
                for (int i = 0; i < 16; i++) w[i] = BinaryPrimitives.ReadUInt32BigEndian(padded.AsSpan(offset + 4 * i));
                for (int i = 16; i < 64; i++)
                {
                    uint a = w[i - 15], b = w[i - 2];
                    w[i] = w[i - 16] + (Rotate(a, 7) ^ Rotate(a, 18) ^ (a >> 3)) + w[i - 7] + (Rotate(b, 17) ^ Rotate(b, 19) ^ (b >> 10));
                }
                uint a0 = h[0], b0 = h[1], c = h[2], d = h[3], e = h[4], f = h[5], g = h[6], hh = h[7];
                for (int i = 0; i < 64; i++)
                {
                    uint t1 = hh + (Rotate(e, 6) ^ Rotate(e, 11) ^ Rotate(e, 25)) + ((e & f) ^ (~e & g)) + K[i] + w[i];
                    uint t2 = (Rotate(a0, 2) ^ Rotate(a0, 13) ^ Rotate(a0, 22)) + ((a0 & b0) ^ (a0 & c) ^ (b0 & c));
                    hh = g; g = f; f = e; e = d + t1; d = c; c = b0; b0 = a0; a0 = t1 + t2;
                }
                h[0] += a0; h[1] += b0; h[2] += c; h[3] += d; h[4] += e; h[5] += f; h[6] += g; h[7] += hh;
            }
        }
        byte[] result = new byte[32];
        for (int i = 0; i < h.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(4 * i), h[i]);
        return result;
    }
    public static byte[] Hmac(byte[] key, byte[] message)
    {
        if (key.Length > 64) key = Hash(key);
        byte[] inner = new byte[checked(64 + message.Length)], outer = new byte[96];
        for (int i = 0; i < 64; i++) { byte value = i < key.Length ? key[i] : (byte)0; inner[i] = (byte)(value ^ 0x36); outer[i] = (byte)(value ^ 0x5c); }
        message.CopyTo(inner, 64); Hash(inner).CopyTo(outer, 64);
        return Hash(outer);
    }
    public static byte[] Hkdf(byte[] inputKey, byte[] salt, byte[] info, int length)
    {
        if (length < 0 || length > 255 * 32) throw new ArgumentOutOfRangeException(nameof(length));
        byte[] prk = Hmac(salt, inputKey), previous = [], result = new byte[length];
        for (int offset = 0, block = 1; offset < length; offset += 32, block++)
        {
            previous = Hmac(prk, [.. previous, .. info, (byte)block]);
            previous.AsSpan(0, Math.Min(32, length - offset)).CopyTo(result.AsSpan(offset));
        }
        return result;
    }
    public static bool Equal(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        int difference = 0;
        for (int i = 0; i < a.Length; i++) difference |= a[i] ^ b[i];
        return difference == 0;
    }
}
