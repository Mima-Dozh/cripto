import type {Room, MessageRoom} from '#client/shared/types.js';
import {StateError} from '#client/shared/errors.js';

export function membersOf(room: Room) {
  return room.members?.length
    ? room.members
    : [
        {login: room.a, publicKey: room.publicA},
        {login: room.b, publicKey: room.publicB},
      ];
}

export function isDirectRoom(room: Room) {
  const members = membersOf(room);
  return (
    members.length === 2 &&
    room.a !== room.b &&
    members[0].login === room.a &&
    members[1].login === room.b
  );
}

export function requireDirectRoom(room: Room) {
  if (!isDirectRoom(room)) {
    throw new StateError('Секретный чат рассчитан ровно на двух участников');
  }
  return membersOf(room);
}

export function messageRoom(room: Room): MessageRoom {
  requireDirectRoom(room);
  return {
    id: room.id,
    algorithm: room.algorithm,
    mode: room.mode,
    padding: room.padding,
    participants: membersOf(room).map(member => member.login),
  };
}
