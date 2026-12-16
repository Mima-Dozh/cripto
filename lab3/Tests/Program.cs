using Crypto3;
using System.Numerics;

static void Check(bool ok, string message)
{
    if (!ok)
        throw new Exception(message);
}

static void Reject(Action action)
{
    try
    {
        action();
    }
    catch (ArgumentException)
    {
        return;
    }
    catch (InvalidOperationException)
    {
        return;
    }
    throw new Exception("Expected rejection");
}

static byte Reference(int a, int b, int m)
{
    int p = 0;
    for (int i = 0; i < 8; i++)
        if ((b & (1 << i)) != 0)
            p ^= a << i;
    for (int i = 14; i >= 8; i--)
        if ((p & (1 << i)) != 0)
            p ^= (256 | m) << (i - 8);
    return (byte)p;
}

static BigInteger Product(BigInteger a, BigInteger b)
{
    BigInteger result = 0;
    for (; b > 0; b >>= 1, a <<= 1)
        if (!b.IsEven)
            result ^= a;
    return result;
}
var factory = new CryptoFactory();
var firstCipher = factory.CreateCipher(16, 0x1b);
var secondCipher = factory.CreateCipher(16, 0x1b);
firstCipher.SetKey(new byte[16]);
var initial = firstCipher.EncryptBlock(new byte[16]);
secondCipher.SetKey(Enumerable.Repeat((byte)1, 16).ToArray());
Check(
    !ReferenceEquals(firstCipher, secondCipher) &&
        firstCipher.EncryptBlock(new byte[16]).SequenceEqual(initial),
    "Factory must isolate key schedules");
// Supplied IV: validation, defensive copies, and independent-context decryption.
foreach (int blockSize in new[] { 16, 24, 32 })
{
    foreach (int length in new[] { 0, blockSize - 1, blockSize + 1 })
        Reject(
            () => factory.CreateContext(
                blockSize,
                0x1b,
                new byte[16],
                CipherMode.CBC,
                PaddingMode.PKCS7,
                new byte[length]));
    Reject(
        () => factory.CreateContext(
            blockSize, 0x1b, new byte[16], CipherMode.CBC, PaddingMode.PKCS7, null!));
    foreach (var mode in Enum.GetValues<CipherMode>())
    {
        byte[] iv = Enumerable.Range(0, blockSize).Select(i => (byte)(i + 17)).ToArray();
        byte[] savedIv = (byte[])iv.Clone();
        byte[]? delta;
        if (mode == CipherMode.RandomDelta)
            delta = new byte[blockSize];
        else
            delta = null;
        if (delta != null)
            delta[^1] = 3;
        var encryptor = factory.CreateContext(
            blockSize, 0x1b, new byte[16], mode, PaddingMode.PKCS7, iv, delta);
        iv[0] ^= 255;
        var exposedIv = encryptor.IV;
        exposedIv[0] ^= 255;
        Check(encryptor.IV.SequenceEqual(savedIv), "IV must be defensively copied");
        byte[] plain = new byte[blockSize * 2 + 3];
        byte[] ciphertext = await encryptor.EncryptAsync(plain);
        var decryptor = factory.CreateContext(
            blockSize, 0x1b, new byte[16], mode, PaddingMode.PKCS7, savedIv, delta);
        Check(
            (await decryptor.DecryptAsync(ciphertext)).SequenceEqual(plain),
            "Separate contexts must share the supplied IV");
        var other = factory.CreateContext(
            blockSize, 0x1b, new byte[16], mode, PaddingMode.PKCS7, iv, delta);
        bool same = (await other.EncryptAsync(plain)).SequenceEqual(ciphertext);
        Check(same == (mode == CipherMode.ECB), "IV affects every mode except ECB");
    }
}
Console.WriteLine("IV: sizes, defensive copies, independent contexts and mode behavior: OK");
IField polynomialField = new GaloisField256();
foreach (int polynomial in new[] { -1, 0, 1, 0x1b, 0xff, 0x200, 0x211b, int.MaxValue })
{
    try
    {
        polynomialField.CheckPolynomial(polynomial);
        throw new Exception("Expected rejection of a polynomial whose degree is not 8");
    }
    catch (ArgumentException error)
    {
        Check(error.ParamName == "polynomial", "Degree validation identifies the argument");
        Check(error.Message.StartsWith("Polynomial degree must be exactly 8"), "Degree error");
    }
}
polynomialField.CheckPolynomial(0x11b);
polynomialField.CheckPolynomial(0x11d);
polynomialField.Check(0x1b);
Reject(() => polynomialField.CheckPolynomial(0x100));
Reject(() => polynomialField.CheckPolynomial(0x101));
Reject(() => polynomialField.CheckPolynomial(0x1ff));
Console.WriteLine("Polynomial: degree 8, irreducibility and byte compatibility: OK");
IField field = new GaloisField256();
IBinaryPolynomial polynomials = new BinaryPolynomial();
Check(field.Irreducibles().Length == 30, "30 moduli");
for (int m = 0; m < 256; m++)
{
    byte mod = (byte)m;
    if (!field.Irreducible(mod))
    {
        Reject(() => field.Multiply(0, 0, mod));
        Reject(() => field.Inverse(1, mod));
        Reject(() => new Rijndael(16, mod));
        continue;
    }
    Reject(() => field.Inverse(0, mod));
    var tables = new Substitution(mod);
    for (int a = 0; a < 256; a++)
    {
        Check(tables.Backward(tables.Forward((byte)a)) == a, "S boxes");
        if (a != 0)
            Check(field.Multiply((byte)a, field.Inverse((byte)a, mod), mod) == 1, "Inverse");
        for (int b = 0; b < 256; b++)
            Check(field.Multiply((byte)a, (byte)b, mod) == Reference(a, b, m), "Field product");
    }
}
for (int p = 1; p < 1024; p++)
{
    BigInteger restored = 1;
    foreach (var factor in polynomials.Factor(p))
    {
        var nested = polynomials.Factor(factor.Polynomial);
        Check(nested.Count == 1 && nested[0] == (factor.Polynomial, 1), "Irreducible factor");
        for (int i = 0; i < factor.Count; i++)
            restored = Product(restored, factor.Polynomial);
    }
    Check(restored == p, "Factorization");
}
Check(polynomials.Factor(BigInteger.One << 130).Single() == (new BigInteger(2), 130), "Degree 130");
Reject(() => polynomials.Factor(0));
Reject(() => BinaryPolynomial.Parse("102"));
Reject(() => BinaryPolynomial.Parse(""));
Console.WriteLine("Field: 30 moduli, 1966080 products, inverses, factorization: OK");
string[][] zero = [
    [
        "66e94bd4ef8a2c3b884cfa59ca342b2e",
        "aae06992acbf52a3e8f4a96ec9300bd7",
        "dc95c078a2408989ad48a21492842087"
    ],
    [
        "a92732eb488d8bb98ecd8d95dc9c02e052f250ad369b3849",
        "c6348be20007bac4a8bd62890c8147a2432e760e9a9f9ab8",
        "17004e806faef168fc9cd56f98f070982075c70c8132b945"
    ],
    [
        "a693b288df7dae5b1757640276439230db77c4cd7a871e24d6162e54af434891",
        "f927363ef5b3b4984a9eb9109844152ec167f08102644e3f9028070433df9f2a",
        "c6227e7740b7e53b5cb77865278eab0726f62366d9aabad908936123a1fc8af3"
    ]
];
for (int b = 0; b < 3; b++)
    for (int k = 0; k < 3; k++)
    {
        var r = new Rijndael(16 + 8 * b);
        r.SetKey(new byte[16 + 8 * k]);
        var expected = Convert.FromHexString(zero[b][k]);
        Check(
            r.EncryptBlock(new byte[r.BlockSize]).SequenceEqual(expected),
            "Published Rijndael vector");
        Check(r.DecryptBlock(expected).SequenceEqual(new byte[r.BlockSize]), "Inverse vector");
    }
string[] aes = [
    "69c4e0d86a7b0430d8cdb78070b4c55a",
    "dda97ca4864cdfe06eaf70a0ec0d7191",
    "8ea2b7ca516745bfeafc49904b496089"
];
for (int i = 0; i < 3; i++)
{
    var r = new Rijndael();
    r.SetKey(Enumerable.Range(0, 16 + i * 8).Select(x => (byte)x).ToArray());

    byte[] plain = Convert.FromHexString("00112233445566778899aabbccddeeff"),
           expected = Convert.FromHexString(aes[i]);
    Check(
        r.EncryptBlock(plain.ToArray()).SequenceEqual(expected) &&
            r.DecryptBlock(expected).SequenceEqual(plain),
        "AES vector");
}
var random = new Random(2627);
foreach (byte m in field.Irreducibles())
    foreach (int b in new[] { 16, 24, 32 })
        foreach (int k in new[] { 16, 24, 32 })
        {
            var r = new Rijndael(b, m);
            byte[] key = new byte[k], plain = new byte[b];
            random.NextBytes(key);
            random.NextBytes(plain);
            r.SetKey(key);
            Check(r.RoundKeyCount == Math.Max(b, k) / 4 + 7, "Rounds");
            Check(
                r.DecryptBlock(r.EncryptBlock(plain.ToArray())).SequenceEqual(plain), "Generalized Rijndael");
            byte[] before = r.EncryptBlock(plain.ToArray());
            Reject(() => r.SetKey(new byte[17]));
            Check(r.EncryptBlock(plain.ToArray()).SequenceEqual(before), "Bad key preserves state");
            key[0] ^= 1;
            r.SetKey(key);
            Check(!r.EncryptBlock(plain.ToArray()).SequenceEqual(before), "Key replacement");
        }
Reject(() => new Rijndael().EncryptBlock(new byte[16]));
Reject(() => new Rijndael(20));
Console.WriteLine("Cipher: 12 published vectors, 270 parameter sets, key replacement: OK");
string directory = Path.Combine(Path.GetTempPath(), "lab3-tests-" + Guid.NewGuid());
Directory.CreateDirectory(directory);
try
{
    foreach (int b in new[] { 16, 24, 32 })
        foreach (var mode in Enum.GetValues<CipherMode>())
            foreach (var padding in Enum.GetValues<PaddingMode>())
            {
                var c = new CipherContext(
                    new Rijndael(b),
                    new byte[24],
                    mode,
                    padding,
                    Enumerable.Range(0, b).Select(i => (byte)(255 - i)).ToArray(),
                    workers: 2);
                foreach (int n in new[] { 0, 1, b - 1, b, b + 1, 2 * b, b * 65 })
                {
                    byte[] plain = new byte[n];
                    if (n > 0)
                        plain[0] = 128;
                    Check(
                        (await c.DecryptAsync(await c.EncryptAsync(plain), n)).SequenceEqual(plain),
                        "Boundary roundtrip");
                }
                byte[] data = new byte[65536 + b + 7];
                random.NextBytes(data);
                data[^1] = 0;
                string input = Path.Combine(directory, "input"),
                       enc = Path.Combine(directory, "encrypted"),
                       dec = Path.Combine(directory, "restored");
                await File.WriteAllBytesAsync(input, data);
                await c.EncryptFileAsync(input, enc);
                await c.DecryptFileAsync(enc, dec);
                Check(File.ReadAllBytes(dec).SequenceEqual(data), "Chunked files");
                try
                {
                    await c.EncryptFileAsync(input, enc);
                    throw new Exception("Overwrite accepted");
                }
                catch (IOException)
                {
                }
                File.Delete(enc);
                File.Delete(dec);
                byte[] encrypted = await c.EncryptAsync([1, 2, 3]);
                Reject(() => c.DecryptAsync(encrypted, 999).GetAwaiter().GetResult());
            }
    var r = new Rijndael(32, 0x1d);
    r.SetKey(new byte[32]);

    byte[] plainBlock = Enumerable.Repeat((byte)7, 32).ToArray(),
           encryptedBlock = r.EncryptBlock(plainBlock.ToArray());
    var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(
        _ => Task.Run(() => r.DecryptBlock(encryptedBlock.ToArray()))));
    Check(results.All(x => x.SequenceEqual(plainBlock)), "Concurrent lazy S-box");
}
finally
{
    Directory.Delete(directory, true);
}
Console.WriteLine(
    "Contexts: all modes/paddings, boundary lengths, chunked files and concurrency: OK");
