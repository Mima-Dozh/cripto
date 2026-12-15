export const account = {
  StateRequest: {},
  StateResponse: {
    user: "string",
    contacts: "Contact[]",
    rooms: "Room[]",
  },
} as const;
