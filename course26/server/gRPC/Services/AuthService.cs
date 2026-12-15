using Grpc.Core;

namespace Course26.Server;

public sealed class AuthService(ChatEndpoint endpoint) : Auth.AuthBase
{
    public override Task<SaltResponse> GetSalt(SaltRequest request, ServerCallContext context) =>
        endpoint.Native<SaltResponse>("GetSalt", request, context);

    public override Task<RegisterResponse> Register(RegisterRequest request, ServerCallContext context) =>
        endpoint.Native<RegisterResponse>("Register", request, context);

    public override Task<LoginResponse> Login(LoginRequest request, ServerCallContext context) =>
        endpoint.Native<LoginResponse>("Login", request, context);

    public override Task<LogoutResponse> Logout(LogoutRequest request, ServerCallContext context) =>
        endpoint.Native<LogoutResponse>("Logout", request, context);

}
