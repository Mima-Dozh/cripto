using System.IO.Compression;
using System.Text.Json;
using Crypto4;
namespace Lab4;

// Independent check in residue space: reject every proper maximal subgroup,
// instead of reproducing the coprime-exponent sieve used by the exporter.
public sealed class RootVerifier
{
    public void Run(int limit, string directory, CancellationToken cancellation)
    {
        if (limit < 2) throw new ArgumentOutOfRangeException(nameof(limit));
        int[] phi = Enumerable.Range(0, limit + 1).ToArray(), smallest = new int[limit + 1];
        bool[] exists = new bool[limit + 1]; exists[2] = true; if (limit >= 4) exists[4] = true;
        for (int p = 2; p <= limit; p++)
        {
            if (phi[p] != p) continue;
            for (long j = p; j <= limit; j += p) { phi[j] -= phi[j] / p; if (smallest[j] == 0) smallest[j] = p; }
            if (p == 2) continue;
            for (long power = p; power <= limit; power *= p) { exists[power] = true; if (power * 2 <= limit) exists[power * 2] = true; }
        }
        int[] Factors(int n)
        {
            var result = new List<int>();
            while (n > 1) { int p = smallest[n]; result.Add(p); do { n /= p; } while (n % p == 0); }
            return result.ToArray();
        }
        using var file = File.OpenRead(Path.Combine(directory, "roots.jsonl.gz"));
        using var compressed = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(compressed);
        long total = 0;
        for (int n = 2; ; n++)
        {
            cancellation.ThrowIfCancellationRequested();
            using var document = JsonDocument.Parse(reader.ReadLine() ?? throw new Exception($"Missing modulus {n}"));
            var row = document.RootElement;
            int count = exists[n] ? phi[phi[n]] : 0;
            if (row.GetProperty("n").GetInt32() != n || row.GetProperty("phi").GetInt32() != phi[n] || row.GetProperty("count").GetInt32() != count || row.GetProperty("roots").GetArrayLength() != count)
                throw new Exception($"Incorrect row or root count for n={n}");
            if (!exists[n])
            {
                if (row.GetProperty("generator").ValueKind != JsonValueKind.Null) throw new Exception($"Unexpected generator for n={n}");
            }
            else
            {
                int generator = row.GetProperty("generator").GetInt32();
                var factors = Factors(phi[n]);
                if (generator < 1 || generator >= n || NumberTheory.PowMod(generator, phi[n], n) != 1 || factors.Any(p => NumberTheory.PowMod(generator, phi[n] / p, n) == 1))
                    throw new Exception($"Invalid generator for n={n}");
                var excluded = new bool[n];
                foreach (int p in factors)
                {
                    long step = NumberTheory.PowMod(generator, p, n), residue = 1;
                    for (int i = 0; i < phi[n] / p; i++) { excluded[(int)residue] = true; residue = residue * step % n; }
                }
                var divisors = Factors(n); var seen = new bool[n];
                foreach (var element in row.GetProperty("roots").EnumerateArray())
                {
                    int value = element.GetInt32();
                    if (value < 1 || value >= n || seen[value] || excluded[value]) throw new Exception($"Nonprimitive or duplicate root for n={n}");
                    foreach (int p in divisors) if (value % p == 0) throw new Exception($"Nonunit for n={n}");
                    seen[value] = true;
                }
            }
            total += count;
            if (n % 10000 == 0 || n == limit) Console.WriteLine($"Verified n={n}/{limit}, roots={total}");
            if (n == limit) break;
        }
        if (reader.ReadLine() != null) throw new Exception("Unexpected extra rows");
        Console.WriteLine($"Independent verification: {limit - 1} moduli, {total} distinct primitive roots, all OK");
    }
}
