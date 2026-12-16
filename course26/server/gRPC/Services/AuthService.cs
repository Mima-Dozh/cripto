using Grpc.Core;

namespace Course26.Server;

public sealed class AuthService(ChatEndpoint endpoint) : Auth.AuthBase
{
    public override Task<SaltResponse> GetSalt(SaltRequest request, ServerCallContext context) =>
        endpoint.Call<SaltResponse>("GetSalt", request, context);

    public override Task<RegisterResponse> Register(RegisterRequest request, ServerCallContext context) =>
        endpoint.Call<RegisterResponse>("Register", request, context);

    public override Task<LoginResponse> Login(LoginRequest request, ServerCallContext context) =>
        endpoint.Call<LoginResponse>("Login", request, context);

    public override Task<LogoutResponse> Logout(LogoutRequest request, ServerCallContext context) =>
        endpoint.Call<LogoutResponse>("Logout", request, context);

}
