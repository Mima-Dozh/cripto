using Grpc.Core;

namespace Course26.Server;

public sealed class KeyExchangeService(ChatEndpoint endpoint) : KeyExchange.KeyExchangeBase
{
    public override Task<GetParametersResponse> GetParameters(GetParametersRequest request, ServerCallContext context) =>
        endpoint.Native<GetParametersResponse>("GetParameters", request, context);

    public override Task<PublishKeyResponse> PublishKey(PublishKeyRequest request, ServerCallContext context) =>
        endpoint.Native<PublishKeyResponse>("PublishKey", request, context);

    public override Task<GetPeerKeyResponse> GetPeerKey(GetPeerKeyRequest request, ServerCallContext context) =>
        endpoint.Native<GetPeerKeyResponse>("GetPeerKey", request, context);

}
