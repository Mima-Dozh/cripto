using Course26;
using Grpc.Core;
using Grpc.Net.Client;

if (args is ["--network-config"])
{
    NetworkConfigurationChecks.Run();
    return;
}
if (args is ["--broker-check", var workerUrl])
{
    using var workerChannel = GrpcChannel.ForAddress(workerUrl);
    var worker = new Course26.Infrastructure.BrokerRpc.BrokerTransport.BrokerTransportClient(workerChannel);
    await worker.CheckAsync(new(), deadline: DateTime.UtcNow.AddSeconds(1));
    return;
}
if (args is ["--dh-storage"])
{
    await DhStorageChecks.Run();
    return;
}
if (args is ["--delivery"])
{
    await MessageDeliveryChecks.Run();
    return;
}
if (args is ["--rabbitmq-processes", var processBootstrapServers])
{
    await RabbitProcessChecks.Run(processBootstrapServers);
    return;
}
if (args is ["--dh", var dhDirectory])
{
    DhChecks.Run(dhDirectory);
    return;
}
if (args is ["--redis", var redisConnection])
{
    await RedisChecks.Run(redisConnection);
    return;
}
if (args is ["--rabbitmq-restart", var rabbitUri, var container])
{
    await RabbitChecks.Restart(rabbitUri, container);
    return;
}
if (args is ["--rabbitmq", var bootstrapServers])
{
    await RabbitChecks.Run(bootstrapServers);
    return;
}
if (args is ["--migrations"])
{
    await MigrationChecks.Run();
    return;
}
if (args is ["--di", var parametersDirectory])
{
    await DependencyInjectionChecks.Run(parametersDirectory);
    return;
}
if (args is ["--di"])
{
    await DependencyInjectionChecks.Run();
    return;
}
using var channel = GrpcChannel.ForAddress("http://" + args[0]);
var client = new Account.AccountClient(channel);
var auth = new Auth.AuthClient(channel);
try
{
    await client.StateAsync(new StateRequest());
    throw new Exception("Unauthenticated state accepted");
}
catch (RpcException e) when (e.StatusCode == StatusCode.Unauthenticated) { }
string salt = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
var credentials = new RegisterRequest {
    Login = "native_client", Salt = salt, Hash = TestCredentials.PasswordHash("Native-test-26", salt)
};
await auth.RegisterAsync(credentials);
var saltReply = await auth.GetSaltAsync(new SaltRequest { Login = credentials.Login });
if (saltReply.Salt != salt)
    throw new Exception("Wrong password salt");
var login = await auth.LoginAsync(new LoginRequest {
    Login = credentials.Login, Hash = TestCredentials.PasswordHash("Native-test-26", saltReply.Salt)
});
if (login.Token.Length == 0)
    throw new Exception("Missing token");
var headers = new Metadata { { "authorization", "Bearer " + login.Token } };
if ((await client.StateAsync(new StateRequest(), headers)).User != credentials.Login)
    throw new Exception("Wrong user");
await auth.LogoutAsync(new LogoutRequest(), headers);
Console.WriteLine("Native HTTP/2 gRPC: OK");
