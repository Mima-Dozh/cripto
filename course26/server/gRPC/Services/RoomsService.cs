using Grpc.Core;

namespace Course26.Server;

public sealed class RoomsService(ChatEndpoint endpoint) : Rooms.RoomsBase
{
    public override Task<RoomCreateResponse> RoomCreate(RoomCreateRequest request, ServerCallContext context) =>
        endpoint.Call<RoomCreateResponse>("RoomCreate", request, context);

    public override Task<RoomLeaveResponse> RoomLeave(RoomLeaveRequest request, ServerCallContext context) =>
        endpoint.Call<RoomLeaveResponse>("RoomLeave", request, context);

    public override Task<RoomCloseResponse> RoomClose(RoomCloseRequest request, ServerCallContext context) =>
        endpoint.Call<RoomCloseResponse>("RoomClose", request, context);
}
