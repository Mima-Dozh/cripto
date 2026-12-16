import {Auth} from '#client/rpc/gen/auth/auth_pb.js';
import {Account} from '#client/rpc/gen/account/account_pb.js';
import {Chat} from '#client/rpc/gen/chat/chat_pb.js';
import {Contacts} from '#client/rpc/gen/contacts/contacts_pb.js';
import {Rooms} from '#client/rpc/gen/rooms/rooms_pb.js';
import {KeyExchange} from '#client/rpc/gen/key-exchange/key-exchange_pb.js';

// UI route aliases refer to generated method descriptors, never to wire schemas.
export const rpcMethods = {
  'auth/salt': Auth.method.getSalt,
  register: Auth.method.register,
  login: Auth.method.login,
  logout: Auth.method.logout,
  state: Account.method.state,
  'contact/request': Contacts.method.contactRequest,
  'contact/answer': Contacts.method.contactAnswer,
  'contact/remove': Contacts.method.contactRemove,
  'room/create': Rooms.method.roomCreate,
  'room/leave': Rooms.method.roomLeave,
  'room/close': Rooms.method.roomClose,
  'room/send': Chat.method.roomSend,
  'room/cancel': Chat.method.roomCancel,
  'room/receive': Chat.method.roomReceive,
  'room/ack': Chat.method.roomAck,
  'key/parameters': KeyExchange.method.getParameters,
  'key/publish': KeyExchange.method.publishKey,
  'key/peer': KeyExchange.method.getPeerKey,
  'room/message-status': Chat.method.roomMessageStatus,
} as const;
