using Crypto3;

public sealed class LabApplication(
    IField field,
    IBinaryPolynomial polynomials,
    ICryptoFactory factory,
    Demo demo)
{
    public async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args is ["field"])
                foreach (byte m in field.Irreducibles())
                    Console.WriteLine($"0x1{m:X2}");
            else if (args is ["factor", var binary])
            {
                var factors = polynomials.Factor(BinaryPolynomial.Parse(binary));
                if (factors.Count == 0)
                    Console.WriteLine("1");
                else
                    Console.WriteLine(string.Join(
                        " ",
                        factors.Select(f => $"({BinaryPolynomial.Format(f.Polynomial)})^{f.Count}")));
            }

            else if (args.Length is 1 or 2 && args[0] == "demo")
            {
                if (args.Length == 2)
                    await demo.Run(args[1]);
                else
                    await demo.Run("demo");
            }

            else if ((args.Length == 6 && args[0] == "block") ||
                     (args.Length is 10 or 11 && args[0] == "file"))
            {
                if (args[1] is not ("encrypt" or "decrypt"))
                    throw new ArgumentException("Expected encrypt or decrypt");
                int block = ReadBlockSize(args[2]);
                byte[] modulus = Convert.FromHexString(args[3]);
                if (modulus.Length != 1)
                    throw new ArgumentException("Modulus must be one hex byte");
                var key = Convert.FromHexString(args[4]);
                if (args[0] == "block")
                {
                    var cipher = factory.CreateCipher(block, modulus[0]);
                    cipher.SetKey(key);
                    var input = Convert.FromHexString(args[5]);
                    byte[] output;
                    if (args[1] == "encrypt")
                        output = cipher.EncryptBlock(input);
                    else
                        output = cipher.DecryptBlock(input);
                    Console.WriteLine(Convert.ToHexString(output));
                }
                else
                {
                    if (!Enum.GetNames<CipherMode>().Contains(args[5]) ||
                        !Enum.GetNames<PaddingMode>().Contains(args[6]))
                        throw new ArgumentException("Unknown mode/padding");
                    var mode = Enum.Parse<CipherMode>(args[5]);
                    var padding = Enum.Parse<PaddingMode>(args[6]);
                    if (mode == CipherMode.RandomDelta && args.Length != 11)
                        throw new ArgumentException("RandomDelta requires DELTA_HEX");
                    byte[]? delta;
                    if (args.Length == 11)
                        delta = Convert.FromHexString(args[10]);
                    else
                        delta = null;
                    var context = factory.CreateContext(
                        block,
                        modulus[0],
                        key,
                        mode,
                        padding,
                        Convert.FromHexString(args[7]),
                        delta);
                    if (args[1] == "encrypt")
                        await context.EncryptFileAsync(args[8], args[9]);
                    else
                        await context.DecryptFileAsync(args[8], args[9]);
                    Console.WriteLine("OK");
                }
            }
            else
                throw new ArgumentException(
                    "lab3 field | factor BINARY | demo [directory] | "
                    + "block encrypt|decrypt BITS_OR_ASK MOD KEY BLOCK | "
                    + "file encrypt|decrypt BITS_OR_ASK MOD KEY MODE PADDING "
                    + "IV_HEX INPUT OUTPUT [DELTA]");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Error: " + e.Message);
            return 1;
        }
    }

    static int ReadBlockSize(string value)
    {
        if (value == "ask")
        {
            while (true)
            {
                Console.Write("Размер блока в битах (128, 192 или 256): ");
                string? input = Console.ReadLine();
                if (input == null)
                    throw new ArgumentException("Ввод размера блока прерван");
                if (int.TryParse(input, out int bits) && bits is 128 or 192 or 256)
                    return bits / 8;
                Console.WriteLine("Введите 128, 192 или 256.");
            }
        }

        if (int.TryParse(value, out int blockBits) && blockBits is 128 or 192 or 256)
            return blockBits / 8;
        throw new ArgumentException("Block bits must be 128, 192, 256 or ask");
    }

}
