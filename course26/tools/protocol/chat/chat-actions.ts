export const chatActions = {
  RoomCancelRequest: {
    room: "string",
    id: "string",
  },
  RoomCancelResponse: {
    ok: "bool",
  },
  RoomReceiveRequest: {
    room: "string",
  },
  RoomReceiveResponse: {
    message: "EncryptedMessageFragment",
    receipt: "string",
  },
  RoomAckRequest: {
    room: "string",
    receipt: "string",
  },
  RoomAckResponse: {
    ok: "bool",
  },
  SendMessageResponse: {
    ok: "bool",
    messageId: "string",
    status: "string",
  },
  RoomMessageStatusRequest: {
    room: "string",
    messageId: "string",
  },
  RoomMessageStatusResponse: {
    messageId: "string",
    status: "string",
    parts: "uint32",
    acceptedParts: "uint32",
    sentParts: "uint32",
    deliveredParts: "uint32",
  },
} as const;
