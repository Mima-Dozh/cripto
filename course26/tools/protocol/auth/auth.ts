export const auth = {
  RegisterRequest: {
    login: "string",
    hash: "string",
    salt: "string",
  },
  RegisterResponse: {
    ok: "bool",
  },
  LoginRequest: {
    login: "string",
    hash: "string",
  },
  LoginResponse: {
    token: "string",
    user: "string",
  },
  SaltRequest: {
    login: "string",
  },
  SaltResponse: {
    salt: "string",
  },
  LogoutRequest: {},
  LogoutResponse: {
    ok: "bool",
  },
} as const;
