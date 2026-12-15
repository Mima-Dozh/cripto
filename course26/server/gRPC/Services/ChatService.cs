using Grpc.Core;

namespace Course26.Server;

public sealed class ChatService(ChatEndpoint endpoint) : Chat.ChatBase
{
    public override Task<RoomMessageStatusResponse> RoomMessageStatus(RoomMessageStatusRequest request, ServerCallContext context) =>
        endpoint.Native<RoomMessageStatusResponse>("RoomMessageStatus", request, context);

    public override Task<SendMessageResponse> RoomSend(SendMessageRequest request, ServerCallContext context) =>
        endpoint.Native<SendMessageResponse>("RoomSend", request, context);

    public override Task<RoomCancelResponse> RoomCancel(RoomCancelRequest request, ServerCallContext context) =>
        endpoint.Native<RoomCancelResponse>("RoomCancel", request, context);

    public override Task<RoomReceiveResponse> RoomReceive(RoomReceiveRequest request, ServerCallContext context) =>
        endpoint.Native<RoomReceiveResponse>("RoomReceive", request, context);

    public override Task<RoomAckResponse> RoomAck(RoomAckRequest request, ServerCallContext context) =>
        endpoint.Native<RoomAckResponse>("RoomAck", request, context);
}
