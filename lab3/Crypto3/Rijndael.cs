namespace Crypto3;

public sealed class Substitution
{
    readonly byte modulus;
    readonly Lazy<byte[]> forward, backward;

    public Substitution(byte modulus)
    {
        new GaloisField256().Check(modulus);
        this.modulus = modulus;
        forward = new(() => Build(false));
        backward = new(() => Build(true));
    }

    static byte Rotate(byte x, int n) => (byte)((x << n) | (x >> (8 - n)));

    byte[] Build(bool inverse)
    {
        var field = new GaloisField256();
        var table = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            byte x = (byte)i;
            if (inverse)
            {
                byte a = (byte)(Rotate(x, 1) ^ Rotate(x, 3) ^ Rotate(x, 6) ^ 5);
                if (a == 0)
                    table[i] = 0;
                else
                    table[i] = field.Inverse(a, modulus);
            }
            else
            {
                byte a;
                if (x == 0)
                    a = 0;
                else
                    a = field.Inverse(x, modulus);
                table[i] =
                    (byte)(a ^ Rotate(a, 1) ^ Rotate(a, 2) ^ Rotate(a, 3) ^ Rotate(a, 4) ^ 99);
            }
        }
        return table;
    }

    public byte Forward(byte x) => forward.Value[x];

    public byte Backward(byte x) => backward.Value[x];

    public byte Multiply(byte a, byte b) => GaloisField256.MultiplyUnchecked(a, b, modulus);
}

public sealed class RijndaelKeyExpansion(int blockSize, Substitution tables) : IKeyExpansion
{
    public byte[][] Expand(byte[] key)
    {
        if (key.Length is not (16 or 24 or 32))
            throw new ArgumentException("Size must be 16, 24 or 32 bytes");

        int nk = key.Length / 4, nr = Math.Max(nk, blockSize / 4) + 6;
        byte[] expanded = new byte[blockSize * (nr + 1)];
        key.CopyTo(expanded, 0);
        byte rcon = 1;
        byte[] t = new byte[4];
        for (int i = nk; i < expanded.Length / 4; i++)
        {
            Array.Copy(expanded, 4 * (i - 1), t, 0, t.Length);
            if (i % nk == 0)
            {
                byte first = t[0];
                t[0] = t[1];
                t[1] = t[2];
                t[2] = t[3];
                t[3] = first;
                for (int j = 0; j < 4; j++)
                    t[j] = tables.Forward(t[j]);
                t[0] ^= rcon;
                rcon = tables.Multiply(rcon, 2);
            }

            else if (nk > 6 && i % nk == 4)
                for (int j = 0; j < 4; j++)
                    t[j] = tables.Forward(t[j]);
            for (int j = 0; j < 4; j++)
                expanded[4 * i + j] = (byte)(expanded[4 * (i - nk) + j] ^ t[j]);
        }
        return Enumerable.Range(0, nr + 1)
            .Select(r => expanded[(r * blockSize)..((r + 1) * blockSize)])
            .ToArray();
    }
}

public sealed class RijndaelRoundFunction(int blockSize, Substitution tables) : IRoundFunction
{
    static readonly byte[] forwardCoefficients = [2, 3, 1, 1];
    static readonly byte[] backwardCoefficients = [14, 11, 13, 9];

    public static byte[] Xor(byte[] a, byte[] b)
    {
        if (a.Length != b.Length)
            throw new ArgumentException("XOR sizes differ");

        for (int i = 0; i < a.Length; i++)
            a[i] ^= b[i];
        return a;
    }

    void Shift(byte[] state, bool inverse)
    {
        int columns = blockSize / 4;
        for (int row = 1; row < 4; row++)
        {
            int shift = row;
            if (columns == 8 && row >= 2)
                shift++;
            if (inverse)
                shift = columns - shift;

            for (int step = 0; step < shift; step++)
                ShiftRowLeft(state, row, columns);
        }
    }

    static void ShiftRowLeft(byte[] state, int row, int columns)
    {
        byte first = state[row];
        for (int column = 0; column < columns - 1; column++)
            state[4 * column + row] = state[4 * (column + 1) + row];
        state[4 * (columns - 1) + row] = first;
    }

    void Mix(byte[] state, bool inverse)
    {
        byte[] coefficients;
        if (inverse)
            coefficients = backwardCoefficients;
        else
            coefficients = forwardCoefficients;
        byte a0, a1, a2, a3;
        for (int c = 0; c < blockSize; c += 4)
        {
            a0 = state[c];
            a1 = state[c + 1];
            a2 = state[c + 2];
            a3 = state[c + 3];

            for (int r = 0; r < 4; r++)
            {
                byte value = tables.Multiply(a0, coefficients[(4 - r) % 4]);
                value ^= tables.Multiply(a1, coefficients[(5 - r) % 4]);
                value ^= tables.Multiply(a2, coefficients[(6 - r) % 4]);
                value ^= tables.Multiply(a3, coefficients[(7 - r) % 4]);
                state[c + r] = value;
            }
        }
    }

    public byte[] Transform(byte[] block, byte[] key) => Forward(block, key, false);

    void Check(byte[] block, byte[] key)
    {
        if (blockSize is not (16 or 24 or 32))
            throw new ArgumentException("Size must be 16, 24 or 32 bytes");
        if (block.Length != blockSize || key.Length != blockSize)
            throw new ArgumentException("Invalid round input size");
    }

    public byte[] Forward(byte[] block, byte[] key, bool final)
    {
        Check(block, key);
        byte[] state = block;
        for (int i = 0; i < state.Length; i++)
            state[i] = tables.Forward(state[i]);
        Shift(state, false);
        if (!final)
            Mix(state, false);
        return Xor(state, key);
    }

    public byte[] Backward(byte[] block, byte[] key, bool final)
    {
        Check(block, key);
        byte[] state = block;
        Shift(state, true);
        for (int i = 0; i < state.Length; i++)
            state[i] = tables.Backward(state[i]);
        state = Xor(state, key);
        if (!final)
            Mix(state, true);
        return state;
    }
}
public sealed class Rijndael : ISymmetricCipher
{
    public int BlockSize { get; }
    readonly RijndaelKeyExpansion expansion;
    readonly RijndaelRoundFunction round;
    byte[][] keys = [];

    public int RoundKeyCount => keys.Length;

    public Rijndael(int blockSize = 16, byte modulus = 0b0001_1011)
    {
        if (blockSize is not (16 or 24 or 32))
            throw new ArgumentException("Size must be 16, 24 or 32 bytes");
        BlockSize = blockSize;
        var tables = new Substitution(modulus);
        expansion = new(blockSize, tables);
        round = new(blockSize, tables);
    }

    public void SetKey(byte[] key) => keys = expansion.Expand(key);

    void Check(byte[] block)
    {
        if (keys.Length == 0)
            throw new InvalidOperationException("Key has not been set");
        if (block.Length != BlockSize)
            throw new ArgumentException("Invalid block size");
    }

    public byte[] EncryptBlock(byte[] block)
    {
        Check(block);
        byte[] state = block;
        RijndaelRoundFunction.Xor(state, keys[0]);
        for (int r = 1; r < keys.Length; r++)
            state = round.Forward(state, keys[r], r == keys.Length - 1);
        return state;
    }

    public byte[] DecryptBlock(byte[] block)
    {
        Check(block);
        byte[] state = block;
        RijndaelRoundFunction.Xor(state, keys[^1]);
        for (int r = keys.Length - 2; r >= 0; r--)
            state = round.Backward(state, keys[r], r == 0);
        return state;
    }
}
