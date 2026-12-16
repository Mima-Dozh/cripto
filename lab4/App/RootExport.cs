using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Crypto4;
namespace Lab4;

public sealed class RootExport(IPrimitiveRoots roots)
{
    public void Run(int limit, string directory, CancellationToken cancellation)
    {
        if (limit < 2) throw new ArgumentOutOfRangeException(nameof(limit));
        Directory.CreateDirectory(directory);
        string outputPath = Path.Combine(directory, "roots.jsonl.gz");
        string summaryPath = Path.Combine(directory, "summary.csv");
        if (File.Exists(outputPath) || File.Exists(summaryPath) || File.Exists(Path.Combine(directory, "statistics.json")))
            throw new IOException("Output already exists; choose a new directory");
        var watch = Stopwatch.StartNew();
        long totalRoots = 0; int cyclicModuli = 0;
        using (var file = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024))
        using (var compressed = new GZipStream(file, CompressionLevel.Fastest))
        using (var writer = new Utf8JsonWriter(compressed))
        using (var summary = new StreamWriter(new FileStream(summaryPath, FileMode.CreateNew), new UTF8Encoding(false)))
        {
            summary.WriteLine("n,phi,generator,count");
            for (int n = 2; ; n++)
            {
                cancellation.ThrowIfCancellationRequested();
                var row = roots.FindSmall(n);
                // Range and uniqueness checks cover every emitted root, including the full 10^5 run.
                var seen = new bool[n];
                foreach (int root in row.Roots)
                {
                    if (root < 1 || root >= n || seen[root]) throw new InvalidOperationException("Duplicate or out-of-range root");
                    seen[root] = true;
                }
                writer.WriteStartObject(); writer.WriteNumber("n", n); writer.WriteNumber("phi", row.Phi);
                if (row.Generator is int generator) { writer.WriteNumber("generator", generator); cyclicModuli++; }
                else writer.WriteNull("generator");
                writer.WriteNumber("count", row.Roots.Length); writer.WriteStartArray("roots");
                foreach (int root in row.Roots) writer.WriteNumberValue(root);
                writer.WriteEndArray(); writer.WriteEndObject(); writer.Flush(); compressed.WriteByte((byte)'\n'); writer.Reset(compressed);
                summary.WriteLine($"{n},{row.Phi},{row.Generator},{row.Roots.Length}");
                totalRoots += row.Roots.Length;
                if (n % 1000 == 0 || n == limit) Console.WriteLine($"n={n}/{limit}, roots={totalRoots}, elapsed={watch.Elapsed.TotalSeconds:F1}s");
                if (n == limit) break;
            }
        }
        var statistics = new { limit, moduli = limit - 1, cyclicModuli, totalRoots, elapsedSeconds = watch.Elapsed.TotalSeconds, compressedBytes = new FileInfo(outputPath).Length };
        File.WriteAllText(Path.Combine(directory, "statistics.json"), JsonSerializer.Serialize(statistics, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"All roots saved: {Path.GetFullPath(outputPath)}");
    }
}
