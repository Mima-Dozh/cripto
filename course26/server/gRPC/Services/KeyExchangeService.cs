using Grpc.Core;

namespace Course26.Server;

public sealed class KeyExchangeService(ChatEndpoint endpoint) : KeyExchange.KeyExchangeBase
{
    public override Task<GetParametersResponse> GetParameters(GetParametersRequest request, ServerCallContext context) =>
        endpoint.Call<GetParametersResponse>("GetParameters", request, context);

    public override Task<PublishKeyResponse> PublishKey(PublishKeyRequest request, ServerCallContext context) =>
        endpoint.Call<PublishKeyResponse>("PublishKey", request, context);

    public override Task<GetPeerKeyResponse> GetPeerKey(GetPeerKeyRequest request, ServerCallContext context) =>
        endpoint.Call<GetPeerKeyResponse>("GetPeerKey", request, context);

}
