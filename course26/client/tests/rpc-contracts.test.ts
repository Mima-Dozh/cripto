import test from 'node:test';
import assert from 'node:assert/strict';
import {rpcMethods} from '#client/rpc/rpc-methods.js';
import {encode, decode} from './protobuf.ts';

await test('Every RPC has its own request and response, and key exchange has its own service', () => {
  const routes = Object.keys(rpcMethods) as (keyof typeof rpcMethods)[];
  const descriptors = Object.values(rpcMethods);
  assert.equal(
    new Set(descriptors.map(m => m.input.typeName)).size,
    routes.length,
  );
  assert.equal(
    new Set(descriptors.map(m => m.output.typeName)).size,
    routes.length,
  );
  assert.ok(descriptors.every(m => m.methodKind === 'unary'));
  const service = (route: keyof typeof rpcMethods) =>
    rpcMethods[route].parent.name;
  assert.deepEqual(routes.filter(route => service(route) === 'Chat').sort(), [
    'room/ack',
    'room/cancel',
    'room/message-status',
    'room/receive',
    'room/send',
  ]);
  assert.equal(service('state'), 'Account');
  assert.equal(service('contact/request'), 'Contacts');
  assert.equal(service('room/create'), 'Rooms');
  assert.deepEqual(
    decode(
      'SendMessageRequest',
      encode('SendMessageRequest', {
        messageId: 'a'.repeat(32),
        part: 0,
      }),
    ),
    {messageId: 'a'.repeat(32), part: 0},
  );
  assert.equal(service('key/parameters'), 'KeyExchange');
  assert.equal(service('key/publish'), 'KeyExchange');
  assert.equal(service('key/peer'), 'KeyExchange');
  assert.deepEqual(
    decode(
      'RoomCloseRequest',
      encode('RoomCloseRequest', {
        room: 'room-id',
        login: 'ignored',
        publicKey: 'ignored',
      }),
    ),
    {room: 'room-id'},
  );
  assert.deepEqual(
    decode(
      'SaltResponse',
      encode('SaltResponse', {
        salt: 'salt',
        token: 'ignored',
        rooms: [],
      }),
    ),
    {salt: 'salt'},
  );
});
