using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Crypto4;
namespace Lab4;

public sealed class ProcessDemo
{
    static Process Start(params string[] arguments)
    {
        string host = Environment.ProcessPath ?? throw new InvalidOperationException("Missing process path");
        var info = new ProcessStartInfo(host) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) info.ArgumentList.Add(typeof(ProcessDemo).Assembly.Location);
        // Tests may invoke this class from another executable; in that case use DOTNET_HOST_PATH.
        else if (Assembly.GetEntryAssembly() != typeof(ProcessDemo).Assembly)
        {
            info.FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
            info.ArgumentList.Add(typeof(ProcessDemo).Assembly.Location);
        }
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new InvalidOperationException("Cannot start participant");
    }
    static void Stop(Process? process)
    {
        if (process is not null && !process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(); }
    }
    public async Task Run(string algorithm, string? directory, CancellationToken cancellation)
    {
        CipherSuite.Parse(algorithm);
        string text = $"Лабораторная №4: два процесса, DH и {algorithm}. Привет, Боб!";
        using var bob = Start("listen", algorithm, "0");
        var bobError = bob.StandardError.ReadToEndAsync(cancellation);
        Process? alice = null;
        try
        {
            string readyLine = await bob.StandardOutput.ReadLineAsync(cancellation) ?? throw new Exception("Bob exited before readiness: " + await bobError);
            var ready = JsonSerializer.Deserialize<Ready>(readyLine) ?? throw new Exception("Missing readiness");
            alice = Start("connect", algorithm, ready.Port.ToString(), text);
            var aliceOutput = alice.StandardOutput.ReadToEndAsync(cancellation);
            var aliceError = alice.StandardError.ReadToEndAsync(cancellation);
            var bobOutput = bob.StandardOutput.ReadToEndAsync(cancellation);
            await Task.WhenAll(alice.WaitForExitAsync(cancellation), bob.WaitForExitAsync(cancellation));
            if (alice.ExitCode != 0 || bob.ExitCode != 0) throw new Exception($"Peers failed: Alice={alice.ExitCode}: {await aliceError}; Bob={bob.ExitCode}: {await bobError}");
            var a = JsonSerializer.Deserialize<PeerResult>(await aliceOutput) ?? throw new Exception("Alice result missing");
            var b = JsonSerializer.Deserialize<PeerResult>(await bobOutput) ?? throw new Exception("Bob result missing");
            if (a.Pid == b.Pid || a.Pid != alice.Id || b.Pid != bob.Id || a.KeyFingerprint != b.KeyFingerprint || a.MessageHash != b.MessageHash || a.Message != text || b.Message != text)
                throw new Exception("Cross-process exchange verification failed");
            Console.WriteLine($"{algorithm}: Alice PID={a.Pid}, Bob PID={b.Pid}, p={ready.PrimeBits} bits, g={ready.Generator}");
            Console.WriteLine($"  Key fingerprints match: {a.KeyFingerprint}; encrypted message and reply: OK");
            if (directory is not null)
            {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, algorithm + ".json");
                await using var file = new FileStream(path, FileMode.CreateNew);
                await JsonSerializer.SerializeAsync(file, new { ready, alice = a, bob = b }, new JsonSerializerOptions { WriteIndented = true }, cancellation);
            }
        }
        finally { Stop(alice); Stop(bob); alice?.Dispose(); }
    }
}
