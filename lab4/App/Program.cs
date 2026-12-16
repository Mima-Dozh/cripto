using System.Numerics;
using System.Text.Json;
using Crypto4;
using Lab4;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddSingleton<IPrimitiveRoots, PrimitiveRoots>();
services.AddSingleton<IEntropy, SystemEntropy>();
services.AddSingleton<DhGroup>();
services.AddSingleton<IDiffieHellman, DiffieHellman>();
services.AddTransient<RootExport>();
services.AddTransient<RootVerifier>();
services.AddTransient<PeerProtocol>();
services.AddTransient<ProcessDemo>();
using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
try
{
    if (args is ["roots", var modulus])
    {
        var roots = provider.GetRequiredService<IPrimitiveRoots>();
        var n = BigInteger.Parse(modulus, System.Globalization.CultureInfo.InvariantCulture);
        if (!roots.Exists(n)) Console.WriteLine("No primitive roots");
        else
        {
            bool first = true;
            foreach (var root in roots.FindAll(n))
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (!first) Console.Write(' ');
                Console.Write(root); first = false;
            }
            Console.WriteLine();
        }
    }
    else if (args.Length is >= 1 and <= 3 && args[0] == "all-roots")
    {
        int limit = args.Length > 1 ? int.Parse(args[1]) : 100000;
        string directory = args.Length > 2 ? args[2] : Path.Combine("results", "roots-" + Guid.NewGuid().ToString("N"));
        provider.GetRequiredService<RootExport>().Run(limit, directory, cancellation.Token);
    }
    else if (args is ["verify-roots", var limitText, var verifyDirectory])
        provider.GetRequiredService<RootVerifier>().Run(int.Parse(limitText), verifyDirectory, cancellation.Token);
    else if (args.Length is 2 or 3 && args[0] == "listen")
    {
        cancellation.CancelAfter(TimeSpan.FromSeconds(90));
        var result = await provider.GetRequiredService<PeerProtocol>().Listen(CipherSuite.Parse(args[1]), args.Length == 3 ? int.Parse(args[2]) : 9004, ready => Console.WriteLine(JsonSerializer.Serialize(ready)), cancellation.Token);
        Console.WriteLine(JsonSerializer.Serialize(result));
    }
    else if (args.Length is 3 or 4 && args[0] == "connect")
    {
        cancellation.CancelAfter(TimeSpan.FromSeconds(90));
        var result = await provider.GetRequiredService<PeerProtocol>().Connect(CipherSuite.Parse(args[1]), int.Parse(args[2]), args.Length == 4 ? args[3] : "Привет от Алисы", cancellation.Token);
        Console.WriteLine(JsonSerializer.Serialize(result));
    }
    else if (args.Length is >= 1 and <= 3 && args[0] == "dh-demo")
    {
        cancellation.CancelAfter(TimeSpan.FromMinutes(3));
        string algorithm = args.Length > 1 ? args[1] : "all";
        string? directory = args.Length > 2 ? args[2] : null;
        foreach (var suite in algorithm == "all" ? new[] { "DES", "Rijndael128", "Rijndael192", "Rijndael256" } : [algorithm])
            await provider.GetRequiredService<ProcessDemo>().Run(suite, directory, cancellation.Token);
    }
    else throw new ArgumentException("Usage: roots N | all-roots [100000] [DIRECTORY] | verify-roots LIMIT DIRECTORY | dh-demo [all|DES|Rijndael128|Rijndael192|Rijndael256] [DIRECTORY] | listen ALGORITHM [PORT] | connect ALGORITHM PORT [MESSAGE]");
    return 0;
}
catch (Exception e) { Console.Error.WriteLine($"Error: {e.Message}"); return 1; }
