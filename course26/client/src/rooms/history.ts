import type {LocalRoom, Room} from '#client/shared/types.js';
import {all, save} from '#client/storage/storage.js';

export function mergeRooms(remote: Room[], stored: Room[]): LocalRoom[] {
  const active = new Set(remote.map(room => room.id));
  return [
    ...remote.map(room => ({...room, archived: false})),
    ...stored
      .filter(room => !active.has(room.id))
      .map(room => ({
        ...room,
        connected: false,
        peerConnected: false,
        archived: true,
      })),
  ];
}

export async function roomHistory(
  db: IDBDatabase,
  remote: Room[],
): Promise<LocalRoom[]> {
  const stored = await all(db, 'rooms');
  const previous = new Map(stored.map(room => [room.id, room]));
  for (const room of remote) {
    const record = {...room, connected: false, peerConnected: false};
    if (JSON.stringify(previous.get(room.id)) !== JSON.stringify(record)) {
      await save(db, 'rooms', record);
    }
  }
  return mergeRooms(remote, stored);
}
