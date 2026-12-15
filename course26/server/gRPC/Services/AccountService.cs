using Grpc.Core;

namespace Course26.Server;

public sealed class AccountService(ChatEndpoint endpoint) : Account.AccountBase
{
    public override Task<StateResponse> State(StateRequest request, ServerCallContext context) =>
        endpoint.Native<StateResponse>("State", request, context);
}
