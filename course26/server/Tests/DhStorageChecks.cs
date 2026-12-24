using Course26.ApplicationCore;
using Course26.Infrastructure;
using Course26.Server.DataAccess;
using Microsoft.Data.Sqlite;

static class DhStorageChecks
{
    public static async Task Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), "course26-dh-storage-" + Guid.NewGuid());
        var parameters = DiffieHellmanConfiguration.LegacyParameters;
        try
        {
            using (var database = new Database(directory))
            {
                if (database.GetDhParameters() != null)
                    throw new Exception("Fresh database unexpectedly contains parameters");
                if (database.GetOrAddDhParameters(parameters) != parameters)
                    throw new Exception("Parameters were not saved");
                if (database.GetOrAddDhParameters(parameters with { GeneratorHex = "04" }) != parameters)
                    throw new Exception("Existing parameters were overwritten");
            }
            using (var database = new Database(directory))
            {
                if (new DiffieHellmanConfiguration(database).Parameters != parameters)
                    throw new Exception("Parameters changed after database restart");
            }
            string concurrentDirectory = Path.Combine(directory, "concurrent");
            using var barrier = new Barrier(2);
            var tasks = Enumerable.Range(0, 2).Select(index => Task.Run(() =>
            {
                using var database = new Database(concurrentDirectory);
                if (!barrier.SignalAndWait(TimeSpan.FromSeconds(15)))
                    throw new TimeoutException("DH writer did not start");
                return database.GetOrAddDhParameters(parameters with
                {
                    GeneratorHex = index == 0 ? "02" : "04",
                });
            })).ToArray();
            var results = await Task.WhenAll(tasks);
            if (results[0] != results[1])
                throw new Exception("Concurrent writers returned different groups");
            using (var database = new Database(concurrentDirectory))
            {
                if (new DiffieHellmanConfiguration(database).Parameters != results[0])
                    throw new Exception("Concurrent group was not persisted");
            }
            DhParameters[] invalid =
            [
                parameters with { ModulusHex = "invalid" },
                parameters with { ModulusHex = new string('f', 512) },
                parameters with { GeneratorHex = "01" },
            ];
            for (int i = 0; i < invalid.Length; i++)
            {
                using var database = new Database(Path.Combine(directory, "invalid-" + i));
                database.GetOrAddDhParameters(invalid[i]);
                try
                {
                    _ = new DiffieHellmanConfiguration(database).Parameters;
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                throw new Exception("Invalid persisted DH parameters were accepted");
            }
            if (Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories).Any())
                throw new Exception("DH persistence created a JSON file");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
        Console.WriteLine("DH storage: persistence, restart, concurrent writers, invalid group rejection and SQLite-only storage: OK");
    }
}
