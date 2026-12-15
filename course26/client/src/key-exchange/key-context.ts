import type {Room} from '#client/shared/types.js';
import {requireDirectRoom} from '#client/rooms/rooms.js';

export function keyContext(room: Room) {
  requireDirectRoom(room);
  // Preserve the original context so existing direct chats keep the same keys.
  return JSON.stringify([
    room.id,
    room.a,
    room.b,
    room.algorithm,
    room.mode,
    room.padding,
  ]);
}
