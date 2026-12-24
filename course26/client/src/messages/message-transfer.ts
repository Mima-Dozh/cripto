import {BlockSendQueue} from '#client/messages/block-send-queue.js';
import {verifyBlock} from '#client/crypto/message-blocks.js';
import {hex, random} from '#client/crypto/bytes.js';
import {sendMessageRequest} from '#client/messages/message-request.js';
import {
  IntegrityError,
  StateError,
  ValidationError,
  RpcError,
  HttpError,
} from '#client/shared/errors.js';
import type {
  Bytes,
  FileMetadata,
  MessageRecord,
  MessageTask,
  PartRecord,
  MessageRoom,
  RoomKeys,
  RpcRequests,
  RpcReplies,
} from '#client/shared/types.js';

export interface MessageStorage {
  loadMessage(id: string): Promise<MessageRecord | undefined>;
  saveMessage(message: MessageRecord): Promise<void>;
  parts(messageId?: string): Promise<PartRecord[]>;
  countParts(messageId: string): Promise<number>;
  savePart(part: PartRecord): Promise<void>;
  removePart(id: string): Promise<void>;
}

type MessageRoute = 'room/send' | 'room/receive' | 'room/ack' | 'room/cancel';
export type MessageTransport = <K extends MessageRoute>(
  route: K,
  request: RpcRequests[K],
  signal?: AbortSignal,
) => Promise<RpcReplies[K]>;
export type SendProgress =
  | {type: 'part'; part: number; parts: number}
  | {type: 'encrypt' | 'send'; value: number};
export type ReceiveProgress = {type: 'receive' | 'decrypt'; value: number};

// Receives ready keys. No DH operations, key generation or access to private-key storage.
export class MessageTransfer {
  constructor(
    private readonly user: string,
    private readonly storage: MessageStorage,
    private readonly transport: MessageTransport,
    private readonly compute: MessageTask,
  ) {}

  private validateKeys(room: MessageRoom, ready: RoomKeys) {
    if (
      room.participants.length !== 2 ||
      new Set(room.participants).size !== 2
    ) {
      throw new StateError('Секретный чат рассчитан ровно на двух участников');
    }
    const peers = room.participants.filter(login => login !== this.user);
    if (
      !room.participants.includes(this.user) ||
      ready.room !== room.id ||
      ready.user !== this.user ||
      !peers.length ||
      peers.length !== ready.keys.size ||
      peers.some(login => !ready.keys.has(login))
    ) {
      throw new StateError('Ключ для собеседника ещё не готов');
    }
    return ready.keys.get(peers[0])!;
  }

  async cancel(room: string, id: string): Promise<void> {
    await this.transport('room/cancel', {room, id});
  }

  async send(
    room: MessageRoom,
    ready: RoomKeys,
    data: Bytes,
    meta: FileMetadata,
    signal?: AbortSignal,
    progress: (event: SendProgress) => void = () => {},
  ): Promise<void> {
    signal?.throwIfAborted();
    const secret = this.validateKeys(room, ready);
    if (data.length > 16 * 1024 * 1024 || data.length !== meta.size) {
      throw new ValidationError('Неверный размер сообщения');
    }
    const id = hex(random(16));
    const controller = new AbortController();
    const abort = () => controller.abort(signal?.reason);
    signal?.addEventListener('abort', abort, {once: true});
    let sentParts = 0;
    const queue = new BlockSendQueue(async encryptedFragment => {
      const {part, parts} = encryptedFragment;
      controller.signal.throwIfAborted();
      progress({type: 'part', part, parts});
      controller.signal.throwIfAborted();
      const request = sendMessageRequest(encryptedFragment, room.mode);
      for (let attempt = 0; ; attempt++) {
        try {
          await this.transport('room/send', request, controller.signal);
          break;
        } catch (error) {
          controller.signal.throwIfAborted();
          const retryable =
            error instanceof TypeError ||
            (error instanceof RpcError && error.code === 14) ||
            (error instanceof HttpError && error.status >= 500);
          if (!retryable || attempt >= 2) {
            throw error;
          }
          // Reuse the exact encrypted bytes and messageId/part after a lost response.
          await new Promise(resolve => setTimeout(resolve, 250 * 2 ** attempt));
          controller.signal.throwIfAborted();
        }
      }
      controller.signal.throwIfAborted();
      progress({type: 'send', value: ++sentParts / parts});
    }, controller);
    try {
      await this.compute(
        {
          op: 'sealBlocks',
          data,
          meta,
          key: secret.key,
          config: room,
          address: {
            room: room.id,
            sender: this.user,
            recipient: room.participants.find(user => user !== this.user)!,
            id,
            part: 0,
            parts: 1,
          },
        },
        controller.signal,
        value => progress({type: 'encrypt', value}),
        block => queue.enqueue(block),
      );

      await queue.drain();
      signal?.throwIfAborted();
      await this.storage.saveMessage({
        id: room.id + '|' + this.user + '|' + id,
        room: room.id,
        sender: this.user,
        meta,
        blob: new Blob([data], {type: meta.mime}),
        time: Date.now(),
      });
    } catch (error) {
      controller.abort(error);
      await queue.drain().catch(() => {});
      // An uncertain network response must not revoke a message already accepted by SQLite.
      // Explicit cancellation is different and creates a durable server-side tombstone.
      if (signal?.aborted) {
        await this.cancel(room.id, id).catch(() => {});
      }
      throw error;
    } finally {
      signal?.removeEventListener('abort', abort);
    }
  }

  async receive(
    room: MessageRoom,
    ready: RoomKeys,
    signal?: AbortSignal,
    progress: (event: ReceiveProgress) => void = () => {},
  ): Promise<boolean> {
    signal?.throwIfAborted();
    this.validateKeys(room, ready);
    const packet = await this.transport(
      'room/receive',
      {room: room.id},
      signal,
    );
    signal?.throwIfAborted();
    if (!packet.message) {
      return false;
    }
    const fragment = packet.message;
    const key = ready.keys.get(fragment.sender);
    if (!key || fragment.room !== room.id || fragment.recipient !== this.user) {
      throw new IntegrityError('Неверный отправитель или получатель');
    }
    const messageId = room.id + '|' + fragment.sender + '|' + fragment.id;
    const complete = await this.storage.loadMessage(messageId);
    if (!complete) {
      signal?.throwIfAborted();
      const address = {
        id: messageId + '|' + fragment.part,
        messageId,
        part: fragment.part,
        parts: fragment.parts,
        room: room.id,
        sender: fragment.sender,
        message: fragment.id,
      };
      await verifyBlock(fragment, key.key, room, {
        room: room.id,
        sender: fragment.sender,
        recipient: this.user,
      });
      signal?.throwIfAborted();
      await this.storage.savePart({...address, encryptedBlock: fragment});
    }
    const receivedParts = complete
      ? fragment.parts
      : await this.storage.countParts(messageId);
    progress({type: 'receive', value: receivedParts / fragment.parts});
    // The final block is ACKed only after the complete message is decrypted and saved.
    if (receivedParts === fragment.parts) {
      await this.assemble(
        room.id,
        fragment.sender,
        fragment.id,
        fragment.parts,
        {room, ready},
        signal,
        progress,
      );
    }
    signal?.throwIfAborted();
    await this.transport(
      'room/ack',
      {room: room.id, receipt: packet.receipt},
      signal,
    );
    signal?.throwIfAborted();
    return true;
  }

  private async assemble(
    room: string,
    sender: string,
    id: string,
    parts: number,
    context: {room: MessageRoom; ready: RoomKeys},
    signal?: AbortSignal,
    progress: (event: ReceiveProgress) => void = () => {},
  ) {
    const messageId = room + '|' + sender + '|' + id;
    if (await this.storage.loadMessage(messageId)) {
      return;
    }
    if ((await this.storage.countParts(messageId)) !== parts) {
      return;
    }
    const chunks = await this.storage.parts(messageId);
    signal?.throwIfAborted();
    if (chunks.length !== parts) {
      return;
    }
    const key = context.ready.keys.get(sender);
    if (!key) {
      throw new StateError('Нет ключа отправителя');
    }
    const blocks = chunks.map(chunk => chunk.encryptedBlock);
    progress({type: 'decrypt', value: 0});
    const opened = await this.compute(
      {
        op: 'openBlocks',
        blocks,
        key: key.key,
        config: context.room,
        expected: {room, sender, recipient: this.user},
      },
      signal,
      value => progress({type: 'decrypt', value}),
    );
    const meta = opened.meta;
    const blob = new Blob([opened.data], {type: meta.mime});
    if (blob.size !== meta.size) {
      throw new IntegrityError('Длина файла не совпадает');
    }
    signal?.throwIfAborted();
    await this.storage.saveMessage({
      id: messageId,
      room,
      sender,
      meta,
      blob,
      time: Date.now(),
    });
    for (const chunk of chunks) {
      signal?.throwIfAborted();
      await this.storage.removePart(chunk.id);
    }
  }

  async restoreHistory(
    context: {room: MessageRoom; ready: RoomKeys},
    signal?: AbortSignal,
    progress: (event: ReceiveProgress) => void = () => {},
  ): Promise<void> {
    const visited = new Set<string>();
    for (const part of await this.storage.parts()) {
      if (visited.has(part.messageId) || part.room !== context.room.id) {
        continue;
      }
      visited.add(part.messageId);
      signal?.throwIfAborted();
      await this.assemble(
        part.room,
        part.sender,
        part.message,
        part.parts,
        context,
        signal,
        progress,
      );
    }
  }
}
