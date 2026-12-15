export const rooms = {
  RoomMember: {
    login: "string",
    publicKey: "string",
    connected: "bool",
  },
  Room: {
    id: "string",
    a: "string",
    b: "string",
    algorithm: "string",
    mode: "string",
    padding: "string",
    closed: "uint32",
    publicA: "string",
    publicB: "string",
    connected: "bool",
    peerConnected: "bool",
    dhModulus: "string",
    dhGenerator: "string",
    members: "RoomMember[]",
  },
  RoomCreateRequest: {
    peer: "string",
    algorithm: "string",
    mode: "string",
    padding: "string",
    peers: "string[]",
  },
  RoomCreateResponse: {
    id: "string",
  },
  RoomLeaveRequest: {
    room: "string",
    both: "bool",
  },
  RoomLeaveResponse: {
    ok: "bool",
  },
  RoomCloseRequest: {
    room: "string",
  },
  RoomCloseResponse: {
    ok: "bool",
  },
} as const;
