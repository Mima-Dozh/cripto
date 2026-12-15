import test from 'node:test';
import assert from 'node:assert/strict';
import {mergeRooms} from '#client/rooms/history.js';
import type {Room} from '#client/shared/types.js';

const room: Room = {
  id: 'room-1',
  dhModulus: 'test-modulus',
  dhGenerator: 'test-generator',
  a: 'alice',
  b: 'bob',
  algorithm: 'Twofish',
  mode: 'CBC',
  padding: 'PKCS7',
  closed: 0,
  connected: true,
  peerConnected: true,
};

await test('Missing remote rooms remain readable as local archives', () => {
  const [archived] = mergeRooms([], [room]);
  assert.equal(archived.id, room.id);
  assert.equal(archived.archived, true);
  assert.equal(archived.connected, false);
  assert.equal(archived.peerConnected, false);
  assert.equal(room.connected, true);
});

await test('Server state wins over cached room state without duplicates', () => {
  const remote = {...room, connected: false};
  const result = mergeRooms([remote], [room, {...room, id: 'room-2'}]);
  assert.equal(result.length, 2);
  assert.equal(result[0].archived, false);
  assert.equal(result[0].connected, false);
  assert.equal(result[1].archived, true);
  assert.equal(mergeRooms([], []).length, 0);
});
