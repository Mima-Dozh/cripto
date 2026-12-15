import test from 'node:test';
import assert from 'node:assert/strict';
import {
  schema,
  methods,
  services,
  requestTypes,
  responseTypes,
} from '#client/rpc/rpc-schema.js';
import {encode, decode} from '#client/rpc/rpc.js';

await test('Every RPC has its own request and response, and key exchange has its own service', () => {
  const routes = Object.keys(methods) as (keyof typeof methods)[];
  assert.equal(new Set(Object.values(requestTypes)).size, routes.length);
  assert.equal(new Set(Object.values(responseTypes)).size, routes.length);
  assert.ok(!('Request' in schema));
  assert.ok(!('Response' in schema));
  for (const route of routes) {
    assert.ok(schema[requestTypes[route]]);
    assert.ok(schema[responseTypes[route]]);
  }
  assert.deepEqual(routes.filter(route => services[route] === 'Chat').sort(), [
    'room/ack',
    'room/cancel',
    'room/message-status',
    'room/receive',
    'room/send',
  ]);
  assert.equal(services.state, 'Account');
  assert.equal(services['contact/request'], 'Contacts');
  assert.equal(services['room/create'], 'Rooms');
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
  assert.equal(services['key/parameters'], 'KeyExchange');
  assert.equal(services['key/publish'], 'KeyExchange');
  assert.equal(services['key/peer'], 'KeyExchange');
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
