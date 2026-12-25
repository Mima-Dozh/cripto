using Course26.Configuration;
using Microsoft.Extensions.Configuration;

static class NetworkConfigurationChecks
{
    public static void Run()
    {
        const string setting = "COURSE26_TEST_SETTING";
        string? originalFile = Environment.GetEnvironmentVariable("COURSE26_CONFIG");
        string? originalSetting = Environment.GetEnvironmentVariable(setting);
        string directory = Path.Combine(Path.GetTempPath(), "course26-config-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            Environment.SetEnvironmentVariable(setting, null);
            foreach (string name in new[] { ".env", "network.env" })
            {
                string file = Path.Combine(directory, name);
                File.WriteAllText(file, setting + "=from-file\n");
                foreach (string location in new[] { file, Path.GetRelativePath(Environment.CurrentDirectory, file) })
                {
                    Environment.SetEnvironmentVariable("COURSE26_CONFIG", location);
                    // A plain builder loads providers at Build; ConfigurationManager loads them immediately.
                    using var config = (ConfigurationRoot)new ConfigurationBuilder().AddNetworkConfiguration().Build();
                    using var manager = new ConfigurationManager();
                    manager.AddNetworkConfiguration();
                    if (config[setting] != "from-file" || manager[setting] != "from-file")
                        throw new Exception("Explicit configuration file was not loaded");
                }
            }
            Environment.SetEnvironmentVariable(setting, "from-environment");
            using var overridden = (ConfigurationRoot)new ConfigurationBuilder().AddNetworkConfiguration().Build();
            if (overridden[setting] != "from-environment")
                throw new Exception("Environment must override file settings");
            Environment.SetEnvironmentVariable("COURSE26_CONFIG", Path.Combine(directory, "missing.env"));
            try
            {
                using var missing = (ConfigurationRoot)new ConfigurationBuilder().AddNetworkConfiguration().Build();
                throw new Exception("Missing configuration silently accepted");
            }
            catch (FileNotFoundException) { }
        }
        finally
        {
            Environment.SetEnvironmentVariable("COURSE26_CONFIG", originalFile);
            Environment.SetEnvironmentVariable(setting, originalSetting);
            Directory.Delete(directory, recursive: true);
        }
        Console.WriteLine("Network configuration: hidden files, absolute/relative paths, both builders, environment precedence and missing file: OK");
    }
}
