using System.Buffers.Binary;
using System.Security.Cryptography;
using static Crypto3.RijndaelRoundFunction;
namespace Crypto3;

public enum CipherMode
{
    ECB,
    CBC,
    PCBC,
    CFB,
    OFB,
    CTR,
    RandomDelta
}
public enum PaddingMode
{
    Zeros,
    ANSI_X923,
    PKCS7,
    ISO10126
}
public sealed class CipherContext
{
    readonly ISymmetricCipher cipher;
    readonly CipherMode mode;
    readonly PaddingMode padding;
    readonly byte[] iv, delta;
    readonly int workers;

    public byte[] IV => (byte[])iv.Clone();

    public byte[] Delta => (byte[])delta.Clone();

    public CipherContext(
        ISymmetricCipher cipher,
        byte[] key,
        CipherMode mode,
        PaddingMode padding,
        byte[] iv,
        byte[]? delta = null,
        int workers = 0)
    {
        if (!Enum.IsDefined(mode) || !Enum.IsDefined(padding))
            throw new ArgumentException("Invalid mode or padding");
        if (workers < 0 || workers > 256)
            throw new ArgumentException("Workers must be 1..256 (0: automatic)");
        if (workers == 0)
            this.workers = Math.Min(256, Environment.ProcessorCount);
        else
            this.workers = workers;
        this.cipher = cipher;
        this.mode = mode;
        this.padding = padding;
        ArgumentNullException.ThrowIfNull(iv);
        if (iv.Length != cipher.BlockSize)
            throw new ArgumentException("IV length must match the block size", nameof(iv));
        this.iv = (byte[])iv.Clone();
        if (mode != CipherMode.RandomDelta && delta != null)
            throw new ArgumentException("Delta is only valid for RandomDelta");
        if (delta == null)
            this.delta = RandomNumberGenerator.GetBytes(cipher.BlockSize);
        else
            this.delta = (byte[])delta.Clone();
        if (delta == null)
            this.delta[^1] |= 1;
        if (mode == CipherMode.RandomDelta &&
            (this.delta.Length != cipher.BlockSize || (this.delta[^1] & 1) == 0))
            throw new ArgumentException("Delta must be block-sized and odd");
        cipher.SetKey(key);
    }

    static long PaddedSize(long size, int block, PaddingMode padding)
    {
        long extra = block - size % block;
        if (padding == PaddingMode.Zeros && extra == block)
            extra = 0;
        return checked(size + extra);
    }

    byte[] Pad(byte[] input)
    {
        int size = checked((int)PaddedSize(input.Length, cipher.BlockSize, padding));
        byte[] output = new byte[size];
        input.CopyTo(output, 0);
        int amount = size - input.Length;
        if (amount == 0)
            return output;
        if (padding == PaddingMode.PKCS7)
            output.AsSpan(input.Length).Fill((byte)amount);
        if (padding == PaddingMode.ISO10126)
            RandomNumberGenerator.Fill(output.AsSpan(input.Length, amount - 1));
        if (padding != PaddingMode.Zeros)
            output[^1] = (byte)amount;
        return output;
    }

    byte[] Unpad(byte[] input, long? original)
    {
        int block = cipher.BlockSize;
        if (input.Length % block != 0)
            throw new ArgumentException("Unaligned data");
        int size;
        if (padding == PaddingMode.Zeros)
        {
            if (original == null || original < 0 || original > input.Length ||
                PaddedSize(original.Value, block, padding) != input.Length)
                throw new ArgumentException("Zeros requires original length");
            size = (int)original.Value;
            if (input.AsSpan(size).ContainsAnyExcept((byte)0))
                throw new ArgumentException("Invalid zero padding");
        }
        else
        {
            if (input.Length == 0 || input[^1] == 0 || input[^1] > block)
                throw new ArgumentException("Invalid padding length");
            size = input.Length - input[^1];
            for (int i = size; i < input.Length - 1; i++)
                if ((padding == PaddingMode.PKCS7 && input[i] != input[^1]) ||
                    (padding == PaddingMode.ANSI_X923 && input[i] != 0))
                    throw new ArgumentException("Invalid padding bytes");
            if (original != null && size != original)
                throw new ArgumentException("Original length mismatch");
        }
        return input[..size];
    }

    sealed class Processor(CipherContext owner, bool decrypt)
    {
        byte[] feedback = owner.IV;
        ulong index;

        static byte[] Counter(byte[] initial, byte[] step, ulong index)
        {
            var value = (byte[])initial.Clone();
            var increment = (byte[])step.Clone();

            static void Add(byte[] a, byte[] b)
            {
                int carry = 0;
                for (int j = a.Length - 1; j >= 0; j--)
                {
                    carry += a[j] + b[j];
                    a[j] = (byte)carry;
                    carry >>= 8;
                }
            }
            for (; index > 0; index >>= 1)
            {
                if ((index & 1) != 0)
                    Add(value, increment);
                Add(increment, increment);
            }
            return value;
        }

        public byte[] Process(byte[] input)
        {
            int block = owner.cipher.BlockSize, count = input.Length / block;
            if (input.Length % block != 0)
                throw new ArgumentException("Unaligned data");
            byte[] output = new byte[input.Length];

            byte[] At(int i) => input[(i * block)..((i + 1) * block)];

            byte[] Encrypt(byte[] b) => owner.cipher.EncryptBlock(b);

            byte[] Decrypt(byte[] b) => owner.cipher.DecryptBlock(b);
            bool parallel =
                owner.mode is CipherMode.ECB or CipherMode.CTR or CipherMode.RandomDelta ||
                (decrypt && owner.mode is CipherMode.CBC or CipherMode.CFB or CipherMode.PCBC);
            void Transform(int i)
            {
                var current = At(i);
                byte[] result;
                switch (owner.mode)
                {
                case CipherMode.ECB:
                    if (decrypt)
                        result = Decrypt(current);
                    else
                        result = Encrypt(current);
                    break;
                case CipherMode.CTR:
                    byte[] one = new byte[block];
                    one[^1] = 1;
                    result =
                        Xor(current, Encrypt(Counter(owner.iv, one, checked(index + (ulong)i))));
                    break;
                case CipherMode.RandomDelta:
                    var mask = Counter(owner.iv, owner.delta, checked(index + (ulong)i));
                    if (decrypt)
                        result = Xor(Decrypt(current), mask);
                    else
                        result = Encrypt(Xor(current, mask));
                    break;
                case CipherMode.CBC:
                    if (decrypt)
                    {
                        byte[] decrypted = Decrypt(current);
                        byte[] previous;
                        if (i == 0)
                            previous = feedback;
                        else
                            previous = At(i - 1);
                        result = Xor(decrypted, previous);
                    }
                    else
                    {
                        result = Encrypt(Xor(current, feedback));
                    }
                    if (!decrypt)
                        feedback = result;
                    break;
                case CipherMode.PCBC:
                    if (decrypt)
                        result = Decrypt(current);
                    else
                        result = Encrypt(Xor(current, feedback));
                    if (!decrypt)
                        feedback = Xor(At(i), result);
                    break;
                case CipherMode.CFB:
                    byte[] previousFeedback;
                    if (decrypt && i > 0)
                        previousFeedback = At(i - 1);
                    else
                        previousFeedback = feedback;
                    result = Xor(current, Encrypt(previousFeedback));
                    if (!decrypt)
                        feedback = result;
                    break;
                case CipherMode.OFB:
                    feedback = Encrypt(feedback);
                    result = Xor(current, feedback);
                    break;
                default:
                    throw new InvalidOperationException();
                }
                result.CopyTo(output, i * block);
            }
            if (parallel && count >= 64 && owner.workers > 1)
                Parallel.For(
                    0,
                    count,
                    new ParallelOptions { MaxDegreeOfParallelism = owner.workers },
                    Transform);
            else
                for (int i = 0; i < count; i++)
                    Transform(i);
            if (decrypt && owner.mode == CipherMode.PCBC)
                for (int i = 0; i < count; i++)
                {
                    var plain = Xor(output[(i * block)..((i + 1) * block)], feedback);
                    feedback = Xor(At(i), plain);
                    plain.CopyTo(output, i * block);
                }
            else if (decrypt && count > 0 && owner.mode is CipherMode.CBC or CipherMode.CFB)
                feedback = At(count - 1);
            index = checked(index + (ulong)count);
            return output;
        }
    }

    public Task<byte[]> EncryptAsync(byte[] input)
    {
        var snapshot = (byte[])input.Clone();
        return Task.Run(() => new Processor(this, false).Process(Pad(snapshot)));
    }

    public Task<byte[]> DecryptAsync(byte[] input, long? originalSize = null)
    {
        var snapshot = (byte[])input.Clone();
        return Task.Run(() => Unpad(new Processor(this, true).Process(snapshot), originalSize));
    }

    public Task EncryptFileAsync(string input, string output) => ProcessFileAsync(
        input, output, false);

    public Task DecryptFileAsync(string input, string output) => ProcessFileAsync(
        input, output, true);

    async Task ProcessFileAsync(string inputPath, string outputPath, bool decrypt)
    {
        if (File.Exists(outputPath))
            throw new IOException("Output file already exists");
        await using var input =
            new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        long original = input.Length, payload = original;
        byte[] header = new byte[16];
        byte[] magic = "CLAB1\r\n\0"u8.ToArray();
        if (decrypt)
        {
            await input.ReadExactlyAsync(header);
            if (!header.AsSpan(0, 8).SequenceEqual(magic))
                throw new ArgumentException("Invalid lab1 header");
            original = checked((long)BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8)));
            payload -= 16;
            if (PaddedSize(original, cipher.BlockSize, padding) != payload)
                throw new ArgumentException("File length does not match header");
        }
        else
        {
            magic.CopyTo(header, 0);
            BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(8), (ulong)original);
        }
        string temporary =
            outputPath + ".tmp-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        try
        {
            await using (
                var output = new FileStream(
                    temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                if (!decrypt)
                    await output.WriteAsync(header);
                var processor = new Processor(this, decrypt);
                int chunk = 65536 / cipher.BlockSize * cipher.BlockSize;
                long written = 0, remaining = payload;
                while (remaining > chunk)
                {
                    byte[] data = new byte[chunk];
                    await input.ReadExactlyAsync(data);
                    await output.WriteAsync(processor.Process(data));
                    written += chunk;
                    remaining -= chunk;
                }
                byte[] tail = new byte[checked((int)remaining)];
                await input.ReadExactlyAsync(tail);
                if (decrypt)
                    await output.WriteAsync(Unpad(processor.Process(tail), original - written));
                else
                    await output.WriteAsync(processor.Process(Pad(tail)));
                if (input.ReadByte() != -1)
                    throw new IOException("Input file changed");
            }
            File.Move(temporary, outputPath, false);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
