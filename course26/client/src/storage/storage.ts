import {StorageError} from '#client/shared/errors.js';
import type {Stores} from '#client/shared/types.js';
export async function database(user: string): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open('course26-' + user, 3);
    request.onupgradeneeded = () => {
      for (const name of ['keys', 'messages', 'parts', 'rooms']) {
        if (!request.result.objectStoreNames.contains(name)) {
          request.result.createObjectStore(name, {keyPath: 'id'});
        }
      }
      const parts = request.transaction!.objectStore('parts');
      if (!parts.indexNames.contains('messageId')) {
        parts.createIndex('messageId', 'messageId');
      }
    };
    request.onsuccess = () => {
      request.result.onversionchange = () => request.result.close();
      resolve(request.result);
    };
    request.onblocked = () =>
      reject(
        new StorageError('Закройте другие вкладки чата и обновите страницу'),
      );
    request.onerror = () =>
      reject(
        new StorageError('Не удалось открыть локальную базу', {
          cause: request.error,
        }),
      );
  });
}
export function save<K extends keyof Stores>(
  db: IDBDatabase,
  store: K,
  value: Stores[K],
): Promise<void> {
  return new Promise((resolve, reject) => {
    const t = db.transaction(store, 'readwrite');
    t.objectStore(store).put(value);
    t.oncomplete = () => resolve();
    t.onerror = () =>
      reject(
        new StorageError('Ошибка записи в локальную базу', {cause: t.error}),
      );
    t.onabort = () =>
      reject(new StorageError('Не удалось сохранить данные', {cause: t.error}));
  });
}
export function load<K extends keyof Stores>(
  db: IDBDatabase,
  store: K,
  id: string,
): Promise<Stores[K] | undefined> {
  return new Promise((resolve, reject) => {
    const r: IDBRequest<Stores[K] | undefined> = db
      .transaction(store)
      .objectStore(store)
      .get(id);
    r.onsuccess = () => resolve(r.result);
    r.onerror = () =>
      reject(
        new StorageError('Не удалось прочитать локальную базу', {
          cause: r.error,
        }),
      );
  });
}
export function all<K extends keyof Stores>(
  db: IDBDatabase,
  store: K,
): Promise<Stores[K][]> {
  return new Promise((resolve, reject) => {
    const r: IDBRequest<Stores[K][]> = db
      .transaction(store)
      .objectStore(store)
      .getAll();
    r.onsuccess = () => resolve(r.result);
    r.onerror = () =>
      reject(
        new StorageError('Не удалось прочитать локальную базу', {
          cause: r.error,
        }),
      );
  });
}
export function remove(
  db: IDBDatabase,
  store: keyof Stores,
  id: string,
): Promise<void> {
  return new Promise((resolve, reject) => {
    const t = db.transaction(store, 'readwrite');
    t.objectStore(store).delete(id);
    t.oncomplete = () => resolve();
    t.onerror = () =>
      reject(
        new StorageError('Ошибка записи в локальную базу', {cause: t.error}),
      );
    t.onabort = () =>
      reject(
        new StorageError('Ошибка записи в локальную базу', {cause: t.error}),
      );
  });
}

export function messageParts(
  db: IDBDatabase,
  messageId: string,
): Promise<Stores['parts'][]> {
  return new Promise((resolve, reject) => {
    const request: IDBRequest<Stores['parts'][]> = db
      .transaction('parts')
      .objectStore('parts')
      .index('messageId')
      .getAll(messageId);
    request.onsuccess = () => resolve(request.result);
    request.onerror = () =>
      reject(
        new StorageError('Не удалось прочитать блоки', {cause: request.error}),
      );
  });
}
export function countMessageParts(
  db: IDBDatabase,
  messageId: string,
): Promise<number> {
  return new Promise((resolve, reject) => {
    const request = db
      .transaction('parts')
      .objectStore('parts')
      .index('messageId')
      .count(messageId);
    request.onsuccess = () => resolve(request.result);
    request.onerror = () =>
      reject(
        new StorageError('Не удалось подсчитать блоки', {cause: request.error}),
      );
  });
}
