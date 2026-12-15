export const contacts = {
  Contact: {
    a: "string",
    b: "string",
    requester: "string",
    status: "string",
  },
  ContactRequestRequest: {
    login: "string",
  },
  ContactRequestResponse: {
    ok: "bool",
  },
  ContactAnswerRequest: {
    login: "string",
    accept: "bool",
  },
  ContactAnswerResponse: {
    ok: "bool",
  },
  ContactRemoveRequest: {
    login: "string",
  },
  ContactRemoveResponse: {
    ok: "bool",
  },
} as const;
