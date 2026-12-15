export const key_exchange = {
  GetParametersRequest: {
    room: "string",
  },
  GetParametersResponse: {
    modulusHex: "string",
    generatorHex: "string",
  },
  PublishKeyRequest: {
    room: "string",
    publicKey: "string",
  },
  PublishKeyResponse: {
    ok: "bool",
  },
  GetPeerKeyRequest: {
    room: "string",
  },
  GetPeerKeyResponse: {
    user: "string",
    publicKey: "string",
  },
} as const;
