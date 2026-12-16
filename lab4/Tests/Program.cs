using System.Numerics;
using System.Text;
using Crypto3;
using Crypto4;
using Lab4;

static void Check(bool condition, string description) { if (!condition) throw new Exception(description); }
static void Reject(Action action)
{
    try { action(); } catch (ArgumentException) { return; } catch (InvalidOperationException) { return; } catch (FormatException) { return; }
    throw new Exception("Expected rejection");
}
static byte[] Hex(string value) => Convert.FromHexString(value);
static void Equal(byte[] actual, string expected, string description) => Check(actual.SequenceEqual(Hex(expected)), description);
static int Gcd(int a, int b) { while (b != 0) (a, b) = (b, a % b); return a; }

var roots = new PrimitiveRoots();
for (int n = 2; n <= 512; n++)
{
    int phi = Enumerable.Range(1, n - 1).Count(a => Gcd(a, n) == 1);
    var expected = new List<int>();
    for (int a = 1; a < n; a++)
    {
        if (Gcd(a, n) != 1) continue;
        int power = 1, order = 0;
        do { power = power * a % n; order++; } while (power != 1);
        if (order == phi) expected.Add(a);
    }
    Check(roots.FindAll(n).Select(x => (int)x).Order().SequenceEqual(expected), $"Exhaustive multiplicative orders: n={n}");
    Check(roots.Exists(n) == (expected.Count != 0), "Existence theorem");
    foreach (int a in expected) Check(roots.IsRoot(a, n), "Root criterion");
}
const int limit = 100000;
int[] totient = Enumerable.Range(0, limit + 1).ToArray();
var exists = new bool[limit + 1]; exists[2] = exists[4] = true;
for (int p = 2; p <= limit; p++)
{
    if (totient[p] != p) continue;
    for (int j = p; j <= limit; j += p) totient[j] -= totient[j] / p;
    if (p == 2) continue;
    for (long power = p; power <= limit; power *= p)
    {
        exists[power] = true;
        if (2 * power <= limit) exists[2 * power] = true;
    }
}
for (int n = 2; n <= limit; n++)
{
    Check(roots.Exists(n) == exists[n], $"All moduli existence: {n}");
    Check(NumberTheory.Totient(n) == totient[n], $"Independent totient sieve: {n}");
}
Check(roots.FindAll(2).SequenceEqual(new BigInteger[] { 1 }), "n=2 exponent zero");
Check(roots.FindAll(4).SequenceEqual(new BigInteger[] { 3 }), "n=4");
Check(!roots.FindAll(8).Any(), "n=8 no primitive roots");
BigInteger large = BigInteger.Pow(3, 21);
Check(roots.FindAll(large).Take(5).All(g => roots.IsRoot(g, large)), "Beyond Int32: arbitrary precision lazy enumeration");
Reject(() => roots.FindAll(1)); Reject(() => roots.Exists(-5)); Reject(() => NumberTheory.Factor(0));
for (int n = 2; n < 100; n++) for (int a = -3; a <= 3; a++)
{
    int expected = 1;
    for (int exponent = 0; exponent < 30; exponent++)
    {
        Check(NumberTheory.PowMod(new BigInteger(a), exponent, n) == expected && NumberTheory.PowMod(a, exponent, n) == expected, "Modular power versus repeated multiplication");
        expected = ((expected * a) % n + n) % n;
    }
}
Console.WriteLine("Roots: exact orders for n=2..512; existence and phi for all n<=100000; arbitrary precision: OK");

Equal(Sha256.Hash([]), "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", "SHA256 empty");
Equal(Sha256.Hash("abc"u8), "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "SHA256 abc");
Equal(Sha256.Hash("abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq"u8), "248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1", "SHA256 two blocks");
Equal(Sha256.Hash(Enumerable.Repeat((byte)'a', 1000000).ToArray()), "cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0", "SHA256 million a");
Equal(Sha256.Hmac(Enumerable.Repeat((byte)0x0b, 20).ToArray(), "Hi There"u8.ToArray()), "b0344c61d8db38535ca8afceaf0bf12b881dc200c9833da726e9376c2e32cff7", "RFC4231 case1");
Equal(Sha256.Hmac(Enumerable.Repeat((byte)0xaa, 131).ToArray(), "Test Using Larger Than Block-Size Key - Hash Key First"u8.ToArray()), "60e431591ee0b67f0d8a26aacbf5b77f8e0bc6213728c5140546040f0ee37f54", "RFC4231 long key");
Equal(Sha256.Hkdf(Enumerable.Repeat((byte)0x0b, 22).ToArray(), Hex("000102030405060708090a0b0c"), Hex("f0f1f2f3f4f5f6f7f8f9"), 42), "3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865", "RFC5869 case1");
Reject(() => Sha256.Hkdf([], [], [], 8161));
Console.WriteLine("SHA256, HMAC, HKDF: published known-answer vectors: OK");

var des = new Des(); des.SetKey(Hex("133457799bbcdff1"));
Equal(des.EncryptBlock(Hex("0123456789abcdef")), "85e813540f0ab405", "DES known answer");
Equal(des.DecryptBlock(Hex("85e813540f0ab405")), "0123456789abcdef", "DES inverse");
des.SetKey(new byte[8]); Equal(des.EncryptBlock(new byte[8]), "8ca64de9c1b123a7", "DES zero vector");
Reject(() => des.SetKey(new byte[7])); Equal(des.EncryptBlock(new byte[8]), "8ca64de9c1b123a7", "DES invalid key preserves previous key");
Reject(() => new Des().EncryptBlock(new byte[8])); Reject(() => des.DecryptBlock(new byte[7]));
var random = new Random(2627);
for (int i = 0; i < 200; i++)
{
    byte[] key = new byte[8], plain = new byte[8]; random.NextBytes(key); random.NextBytes(plain);
    des.SetKey(key); var encrypted = des.EncryptBlock(plain);
    Check(des.DecryptBlock(encrypted).SequenceEqual(plain), "DES inverse round trip");
    byte[] odd = Des.WithOddParity(key);
    Check(odd.All(b => (BitOperations.PopCount((uint)b) & 1) == 1), "DES odd parity");
    des.SetKey(odd); Check(des.EncryptBlock(plain).SequenceEqual(encrypted), "Parity bits do not change DES effective key");
}
Console.WriteLine("DES: published vectors, key replacement, odd parity and 200 round trips: OK");

var group = new DhGroup();
Check(group.P.GetBitLength() == 2048 && group.P == 2 * group.Q + 1, "Configured safe-prime group");
Check(NumberTheory.PowMod(group.Generator, 2, group.P) != 1 && NumberTheory.PowMod(group.Generator, group.Q, group.P) == group.P - 1, "Primitive DH generator");
var alice = new DhParticipant(group, 5); var bob = new DhParticipant(group, 7);
byte[] shared = alice.Agree(bob.PublicValue);
Check(shared.SequenceEqual(bob.Agree(alice.PublicValue)), "DH shared secret");
BigInteger expectedSecret = 1;
for (int i = 0; i < 35; i++) expectedSecret = expectedSecret * group.Generator % group.P;
Check(shared.SequenceEqual(group.Encode(expectedSecret)), "DH independent g^(5*7)");
foreach (var invalid in new BigInteger[] { -1, 0, 1, group.P - 1, group.P, group.P + 1, NumberTheory.PowMod(group.Generator, 2, group.P) }) Reject(() => alice.Agree(invalid));
Reject(() => new DhParticipant(group, 6)); Reject(() => group.Decode("ff"));
var entropy = new SystemEntropy();
foreach (string algorithm in new[] { "DES", "Rijndael128", "Rijndael192", "Rijndael256" })
{
    var suite = CipherSuite.Parse(algorithm);
    var a = new SecureChannel(suite, shared, "transcript"u8.ToArray(), entropy);
    var b = new SecureChannel(suite, shared, "transcript"u8.ToArray(), entropy);
    var changed = new SecureChannel(suite, shared, "changed transcript"u8.ToArray(), entropy);
    Check(a.KeyFingerprint == b.KeyFingerprint && a.KeyFingerprint != changed.KeyFingerprint, "KDF transcript binding");
    foreach (int size in new[] { 0, 1, suite.BlockBytes - 1, suite.BlockBytes, suite.BlockBytes + 1, 65536 })
    {
        byte[] plain = new byte[size]; random.NextBytes(plain);
        var record = a.Seal(plain, "alice-to-bob");
        Check(b.Open(record, "alice-to-bob").SequenceEqual(plain), "CBC/PKCS7 authenticated roundtrip");
        Reject(() => b.Open(record, "bob-to-alice")); Reject(() => changed.Open(record, "alice-to-bob"));
        byte[] tag = Hex(record.Tag); tag[0] ^= 1;
        Reject(() => b.Open(record with { Tag = Convert.ToHexString(tag) }, "alice-to-bob"));
        byte[] iv = Hex(record.Iv); iv[0] ^= 1;
        Reject(() => b.Open(record with { Iv = Convert.ToHexString(iv) }, "alice-to-bob"));
        byte[] cipher = Hex(record.Ciphertext); cipher[^1] ^= 1;
        Reject(() => b.Open(record with { Ciphertext = Convert.ToHexString(cipher) }, "alice-to-bob"));
    }
}
Console.WriteLine("DH: shared secret, public-value rejection, four suites, transcript binding and tampering: OK");

foreach (int length in new[] { -1, 0, PeerProtocol.MaximumFrame + 1 })
{
    byte[] header = new byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, length);
    try { await PeerProtocol.Receive<Hello>(new MemoryStream(header), default); throw new Exception("Oversize frame accepted"); } catch (ArgumentException) { }
}
try { await PeerProtocol.Receive<Hello>(new MemoryStream([0, 0, 0, 8, 123]), default); throw new Exception("Truncated frame accepted"); } catch (EndOfStreamException) { }
Console.WriteLine("Protocol: oversized, empty and truncated frames rejected: OK");
