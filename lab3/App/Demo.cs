using Crypto3;
using System.Text;
using RandomNumberGenerator = System.Security.Cryptography.RandomNumberGenerator;

public sealed class Demo(
    IField field,
    IBinaryPolynomial polynomials,
    ICryptoFactory factory)
{
    static Dictionary<string, byte[]> Samples()
    {
        var result = new Dictionary<string, byte[]> {
            ["text.txt"] =
                Encoding.UTF8.GetBytes("Лабораторная работа №3. Поля Галуа и Rijndael.\n"),
            ["empty.bin"] = []
        };
        result["image.ppm"] = Encoding.ASCII.GetBytes("P6\n8 8\n255\n")
                                  .Concat(Enumerable.Range(0, 64).SelectMany(
                                      i => new byte[] { (byte)(i * 4), (byte)(255 - i * 4), 128 }))
                                  .ToArray();
        using var audio = new MemoryStream();
        using (var writer = new BinaryWriter(audio, Encoding.ASCII, true))
        {
            writer.Write("RIFF"u8);
            writer.Write(836);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(8000);
            writer.Write(8000);
            writer.Write((short)1);
            writer.Write((short)8);
            writer.Write("data"u8);
            writer.Write(800);
            for (int i = 0; i < 800; i++)
            {
                if ((i / 9) % 2 == 1)
                    writer.Write((byte)160);
                else
                    writer.Write((byte)96);
            }
        }
        result["melody.wav"] = audio.ToArray();
        var video =
            new List<byte>(Encoding.ASCII.GetBytes("YUV4MPEG2 W8 H8 F2:1 Ip A1:1 C420jpeg\n"));
        for (int i = 0; i < 2; i++)
        {
            video.AddRange("FRAME\n"u8.ToArray());
            byte brightness;
            if (i == 0)
                brightness = 60;
            else
                brightness = 180;
            video.AddRange(Enumerable.Repeat(brightness, 64));
            video.AddRange(Enumerable.Repeat((byte)128, 32));
        }
        result["video.y4m"] = video.ToArray();
        return result;
    }

    public async Task Run(string root)
    {
        Console.WriteLine(
            $"GF(2^8): {Convert.ToHexString(field.Irreducibles())}; count=30; "
            + $"product={field.Multiply(0x57, 0x83, 0x1b):X2}; "
            + $"inverse={field.Inverse(0x53, 0x1b):X2}");
        foreach (var f in polynomials.Factor(BinaryPolynomial.Parse("10001")))
            Console.WriteLine($"Factor: ({BinaryPolynomial.Format(f.Polynomial)})^{f.Count}");
        string directory = Path.Combine(root, "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "originals"));
        var samples = Samples();
        foreach (var (name, bytes) in samples)
            await File.WriteAllBytesAsync(Path.Combine(directory, "originals", name), bytes);
        using var report = new StreamWriter(Path.Combine(directory, "results.csv"));
        await report.WriteLineAsync("block_bits,key_bits,modulus,mode,padding,input,status");
        var random = new Random(2627);
        int memoryChecks = 0, fileChecks = 0;
        foreach (int b in new[] { 16, 24, 32 })
            foreach (int k in new[] { 16, 24, 32 })
                foreach (byte mod in new byte[] { 0x1b, 0x1d, 0x2b })
                {
                    byte[] key = new byte[k];
                    random.NextBytes(key);
                    foreach (var mode in Enum.GetValues<CipherMode>())
                        foreach (var padding in Enum.GetValues<PaddingMode>())
                        {
                            byte[] delta = new byte[b];
                            delta[^1] = 3;
                            byte[]? contextDelta;
                            if (mode == CipherMode.RandomDelta)
                                contextDelta = delta;
                            else
                                contextDelta = null;
                            var context = factory.CreateContext(
                                b,
                                mod,
                                key,
                                mode,
                                padding,
                                RandomNumberGenerator.GetBytes(b),
                                contextDelta,
                                2);
                            byte[] input = new byte[67];
                            random.NextBytes(input);
                            input[^1] = 0;
                            if (!(await context.DecryptAsync(
                                      await context.EncryptAsync(input), input.Length))
                                    .SequenceEqual(input))
                                throw new Exception("Memory mismatch");
                            memoryChecks++;
                            await report.WriteLineAsync(
                                $"{b * 8},{k * 8},{mod:X2},{mode},{padding},pseudorandom,OK");
                            byte demoModulus;
                            if (b == 16)
                                demoModulus = 0x1b;
                            else if (b == 24)
                                demoModulus = 0x1d;
                            else
                                demoModulus = 0x2b;
                            if (k != b || mod != demoModulus)
                                continue;
                            string dest = Path.Combine(directory, $"{b * 8}-{mode}-{padding}");
                            Directory.CreateDirectory(dest);
                            await File.WriteAllTextAsync(
                                Path.Combine(dest, "parameters.txt"),
                                $"block_bits={b * 8}\n"
                                + $"key={Convert.ToHexString(key)}\n"
                                + $"modulus={mod:X2}\nmode={mode}\npadding={padding}\n"
                                + $"iv={Convert.ToHexString(context.IV)}\n"
                                + $"delta={Convert.ToHexString(context.Delta)}\n");
                            foreach (var (name, bytes) in samples)
                            {
                                string enc = Path.Combine(dest, name + ".enc"),
                                       dec = Path.Combine(dest, name);
                                await context.EncryptFileAsync(
                                    Path.Combine(directory, "originals", name), enc);
                                await context.DecryptFileAsync(enc, dec);
                                if (!(await File.ReadAllBytesAsync(dec)).SequenceEqual(bytes))
                                    throw new Exception("File mismatch");
                                fileChecks++;
                                await report.WriteLineAsync(
                                    $"{b * 8},{k * 8},{mod:X2},{mode},{padding},{name},OK");
                            }
                        }
                }
        Console.WriteLine(
            $"Round trips: memory={memoryChecks}, files={fileChecks}, all OK\n"
            + $"Artifacts: {directory}");
    }
}
