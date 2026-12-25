using Course26.Configuration;
using Microsoft.Extensions.Configuration;
using Course26.ApplicationCore;
using Course26.Infrastructure;
using Course26.Server;
using Course26.Server.DataAccess;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

static class DependencyInjectionChecks
{
    public static async Task Run(string? parametersDirectory = null)
    {
        NetworkConfigurationChecks.Run();
        var core = typeof(ChatApplication).Assembly;
        string[] forbidden =
        [
            "Course26.Server",
            "Course26.Infrastructure",
            "Course26.DataAccess",
            "Grpc",
            "Google.Protobuf",
            "Microsoft.AspNetCore",
            "Microsoft.Data.Sqlite",
            "RabbitMQ.Client",
            "StackExchange.Redis",
            "BouncyCastle",
        ];
        if (
            core.GetReferencedAssemblies()
                .Any(a =>
                    forbidden.Any(prefix => a.Name!.StartsWith(prefix, StringComparison.Ordinal))
                )
        )
            throw new Exception("ApplicationCore depends on an outer layer");
        var absent = ChatJson.Read<Request>("{}");
        var explicitFalse = ChatJson.Read<Request>("{\"accept\":false,\"encryptedFragment\":{\"part\":0}}");
        if (
            absent.HasAccept
            || !explicitFalse.HasAccept
            || explicitFalse.Accept != false
            || explicitFalse.EncryptedFragment?.HasPart != true
        )
            throw new Exception("Optional field presence was lost");
        string directory = Path.Combine(Path.GetTempPath(), "course26-di-" + Guid.NewGuid());
        try
        {
            if (parametersDirectory != null)
            {
                using var source = new Database(parametersDirectory);
                using var destination = new Database(directory);
                destination.GetOrAddDhParameters(source.GetDhParameters()
                    ?? throw new Exception("Source database has no DH parameters"));
            }
            else
            {
                using var destination = new Database(directory);
                destination.GetOrAddDhParameters(
                    DiffieHellmanConfiguration.LegacyParameters with { GeneratorHex = "04" }
                );
            }
            var broker = new TestBroker();
            var clock = new TestTimeProvider();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddCourse26(
                ServerOptions.FromConfiguration(
                    new ConfigurationBuilder().AddNetworkConfiguration().Build()
                ) with
                { DataDirectory = directory }
            );
            // Infrastructure can be replaced without changing ChatService or opening a RabbitMQ
            // connection.
            services.AddSingleton<IMessageBroker>(broker);
            services.AddSingleton<TimeProvider>(clock);
            var sessionStore = new TestSessionStore(clock);
            services.AddSingleton<ISessionStore>(sessionStore);
            using (
                var provider = services.BuildServiceProvider(
                    new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }
                )
            )
            {
                var application = provider.GetRequiredService<IChatApplication>();
                var security = provider.GetRequiredService<IServerSecurity>();
                if (!ReferenceEquals(provider.GetRequiredService<IDhParameterStore>(),
                    provider.GetRequiredService<Database>()))
                    throw new Exception("DH parameters do not use the shared database");
                security.PublicValid("4".PadLeft(512, '0'), security.LegacyDhParameters.ModulusHex);
                if (!ReferenceEquals(application, provider.GetRequiredService<ChatApplication>()))
                    throw new Exception("Transports do not share state");
                using var scope = provider.CreateScope();
                if (
                    !ReferenceEquals(
                        application,
                        scope.ServiceProvider.GetRequiredService<IChatApplication>()
                    )
                )
                    throw new Exception("Request scopes must share sessions");
                var store = provider.GetRequiredService<IChatStore>();
                store.CreateRoom("room", "alice", "bobby", "Twofish", "CBC", "PKCS7");
                foreach (var startup in provider.GetServices<IHostedService>())
                    await startup.StartAsync(CancellationToken.None);
                if (!broker.Initialized || broker.Rooms != 1)
                    throw new Exception(
                        "Startup did not restore rooms through the injected broker"
                    );
                Request Credentials(string name)
                {
                    string salt = security.RandomId();
                    return new() { Login = name, Salt = salt, Hash = TestCredentials.PasswordHash("Password-test-26", salt) };
                }
                foreach (string name in new[] { "alice", "bobby" })
                    await application.Invoke("Register", Credentials(name), "", "test", default);
                async Task<Response> Login(string name)
                {
                    var saltReply = await application.Invoke("GetSalt", new() { Login = name }, "", "test", default);
                    return await application.Invoke("Login", new() { Login = name, Hash = TestCredentials.PasswordHash("Password-test-26", saltReply.Salt) }, "", "test", default);
                }
                var alice = await Login("alice");
                var bobby = await Login("bobby");
                string aliceAuth = "Bearer " + alice.Token;
                string bobbyAuth = "Bearer " + bobby.Token;
                await application.Invoke("ContactRequest", new() { Login = "bobby" }, aliceAuth, "test", default);
                await application.Invoke("ContactAnswer", new() { Login = "alice", Accept = true }, bobbyAuth, "test", default);
                var created = await application.Invoke("RoomCreate", new() { Peer = "bobby", Algorithm = "Twofish", Mode = "CBC", Padding = "PKCS7" }, aliceAuth, "test", default);
                var response = await provider.GetRequiredService<ChatEndpoint>().Invoke("State", new Course26.StateRequest(), aliceAuth, "test", default);
                var newRoom = response.Rooms.Single(r => r.Id == created.Id);
                var oldRoom = response.Rooms.Single(r => r.Id == "room");
                if (newRoom.DhModulus != security.NewDhParameters.ModulusHex
                    || newRoom.DhGenerator != security.NewDhParameters.GeneratorHex
                    || oldRoom.DhModulus != security.LegacyDhParameters.ModulusHex)
                    throw new Exception("Room DH parameters lost through protobuf mapping");
                var p = new System.Numerics.BigInteger(Convert.FromHexString(newRoom.DhModulus), true, true);
                var g = System.Numerics.BigInteger.Parse("0" + newRoom.DhGenerator, System.Globalization.NumberStyles.HexNumber);
                string publicKey = Convert.ToHexString(System.Numerics.BigInteger.ModPow(g, 123, p).ToByteArray(true, true)).PadLeft(512, '0');
                await application.Invoke("PublishKey", new() { Room = created.Id, PublicKey = publicKey }, aliceAuth, "test", default);
                await application.Invoke("PublishKey", new() { Room = "room", PublicKey = "4".PadLeft(512, '0') }, aliceAuth, "test", default);
                var credentials = Credentials("di_user");
                await application.Invoke("Register", credentials, "", "test", default);
                var login = await application.Invoke("Login", credentials, "", "test", default);
                var authorization = "Bearer " + login.Token;
                if (
                    (await application.Invoke("State", new(), authorization, "test", default)).User
                    != "di_user"
                )
                    throw new Exception("Session missing");
                sessionStore.Unavailable = true;
                try
                {
                    await application.Invoke("State", new(), authorization, "test", default);
                    throw new Exception("Unavailable session store accepted authentication");
                }
                catch (ChatException e) when (e.Code == ErrorCode.Unavailable) { }
                sessionStore.Unavailable = false;
                clock.Seconds += 43201;
                try
                {
                    await application.Invoke("State", new(), authorization, "test", default);
                    throw new Exception("Expired session accepted");
                }
                catch (ChatException e) when (e.Code == ErrorCode.Unauthenticated) { }
            }
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
        Console.WriteLine(
            "Architecture and DI: independent core, optional fields, shared "
                + "transport state, replaceable broker, startup, session expiry and "
                + "fail-closed authentication: OK"
        );
    }

    sealed class TestSessionStore(TestTimeProvider clock) : ISessionStore
    {
        public bool Unavailable;
        readonly Dictionary<string, (string User, long Expires)> entries = [];

        public Task InitializeAsync() => Task.CompletedTask;

        public Task CreateAsync(string tokenHash, string user, TimeSpan lifetime)
        {
            entries.Add(tokenHash, (user, clock.Seconds + (long)lifetime.TotalSeconds));
            return Task.CompletedTask;
        }

        public Task<string?> GetUserAsync(string tokenHash)
        {
            if (Unavailable)
                throw new InvalidOperationException("Session store unavailable");
            return Task.FromResult(
                entries.TryGetValue(tokenHash, out var entry) && entry.Expires > clock.Seconds
                    ? entry.User
                    : null
            );
        }

        public Task RemoveAsync(string tokenHash)
        {
            entries.Remove(tokenHash);
            return Task.CompletedTask;
        }
    }

    sealed class TestTimeProvider : TimeProvider
    {
        public long Seconds = 100;
        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => Seconds;
    }

    sealed class TestBroker : IMessageBroker
    {
        public bool Initialized;
        public int Rooms;

        public Task InitializeAsync()
        {
            Initialized = true;
            return Task.CompletedTask;
        }

        public Task Ensure(string id, IReadOnlyList<string> members)
        {
            Rooms++;
            return Task.CompletedTask;
        }

        public Task Remove(string id) => throw new NotSupportedException();

        public Task Send(string room, string user, EncryptedMessageFragment encryptedFragment) =>
            throw new NotSupportedException();

        public Task<BrokerMessage> Receive(string room, string user) =>
            throw new NotSupportedException();

        public Task Ack(string reply) => throw new NotSupportedException();
        public Task Discard(DeliveredFragment fragment) => throw new NotSupportedException();

        public void Nack(string reply) => throw new NotSupportedException();
    }
}
