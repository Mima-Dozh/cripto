import {
  load,
  save,
  all,
  remove,
  messageParts,
  countMessageParts,
} from '#client/storage/storage.js';
import type {KeyStorage} from '#client/key-exchange/key-exchange.js';
import type {MessageStorage} from '#client/messages/message-transfer.js';

export function keyStorage(db: IDBDatabase): KeyStorage {
  return {
    load: room => load(db, 'keys', room),
    save: record => save(db, 'keys', record),
  };
}

export function messageStorage(db: IDBDatabase): MessageStorage {
  return {
    loadMessage: id => load(db, 'messages', id),
    saveMessage: message => save(db, 'messages', message),
    parts: id => (id === undefined ? all(db, 'parts') : messageParts(db, id)),
    countParts: id => countMessageParts(db, id),
    savePart: part => save(db, 'parts', part),
    removePart: id => remove(db, 'parts', id),
  };
}
