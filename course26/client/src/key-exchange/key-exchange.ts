import {requireDirectRoom} from '#client/rooms/rooms.js';
import {keyContext} from '#client/key-exchange/key-context.js';
import {StateError} from '#client/shared/errors.js';
import type {
  KeyRecord,
  KeyTask,
  Room,
  RoomKeys,
  DerivedKey,
  DhParameters,
} from '#client/shared/types.js';

export interface KeyStorage {
  load(room: string): Promise<KeyRecord | undefined>;
  save(record: KeyRecord): Promise<void>;
}

export interface KeyExchangeTransport {
  parameters(room: string, signal?: AbortSignal): Promise<DhParameters>;
  publish(room: string, publicKey: string, signal?: AbortSignal): Promise<void>;
  peer(
    room: string,
    signal?: AbortSignal,
  ): Promise<{user: string; publicKey?: string}>;
}

// Owns the DH lifecycle. It never encrypts or transports message fragments.
export class KeyExchange {
  private readonly pending = new Map<string, Promise<KeyRecord>>();
  private readonly derived = new Map<string, DerivedKey>();

  constructor(
    private readonly user: string,
    private readonly storage: KeyStorage,
    private readonly compute: KeyTask,
    private readonly transport: KeyExchangeTransport,
  ) {}

  private async create(room: Room, signal?: AbortSignal) {
    const existing = await this.storage.load(room.id);
    signal?.throwIfAborted();
    if (existing) {
      return existing;
    }
    const parameters = await this.transport.parameters(room.id, signal);
    signal?.throwIfAborted();
    const pair = await this.compute(
      {
        op: 'newKey',
        parameters,
      },
      signal,
    );
    signal?.throwIfAborted();
    const record = {id: room.id, ...pair};
    // Persist before publishing: reconnecting must reuse the same private key.
    await this.storage.save(record);
    return record;
  }

  async join(room: Room, signal?: AbortSignal): Promise<void> {
    signal?.throwIfAborted();
    const members = requireDirectRoom(room);
    if (!members.some(m => m.login === this.user)) {
      throw new StateError('Вы не участник комнаты');
    }
    let pending = this.pending.get(room.id);
    if (!pending) {
      pending = this.create(room, signal);
      this.pending.set(room.id, pending);
    }
    let record: KeyRecord;
    try {
      record = await pending;
    } finally {
      if (this.pending.get(room.id) === pending) {
        this.pending.delete(room.id);
      }
    }
    signal?.throwIfAborted();
    await this.transport.publish(room.id, record.publicKey, signal);
  }

  async prepare(room: Room, signal?: AbortSignal): Promise<RoomKeys | null> {
    signal?.throwIfAborted();
    const members = requireDirectRoom(room);
    if (!members.some(m => m.login === this.user)) {
      throw new StateError('Вы не участник комнаты');
    }
    const record = await this.storage.load(room.id);
    signal?.throwIfAborted();
    const member = members.find(m => m.login !== this.user)!;
    if (!record) {
      return null;
    }
    const remote = await this.transport.peer(room.id, signal);
    signal?.throwIfAborted();
    if (remote.user !== member.login) {
      throw new StateError('Неверный участник обмена ключами');
    }
    if (!remote.publicKey) {
      return null;
    }
    const peer = remote.publicKey;
    const context = keyContext(room);
    const cacheKey = JSON.stringify([context, record.publicKey, peer]);
    let result = this.derived.get(cacheKey);
    if (!result) {
      const parameters = await this.transport.parameters(room.id, signal);
      signal?.throwIfAborted();
      result = await this.compute(
        {
          op: 'derive',
          parameters,
          ...record,
          peer,
          context,
        },
        signal,
      );
      signal?.throwIfAborted();
      this.derived.set(cacheKey, result);
    }
    const keys = new Map([[member.login, result]]);
    signal?.throwIfAborted();
    // Only derived encryption material crosses into the messaging component.
    return {room: room.id, user: this.user, keys};
  }
}
