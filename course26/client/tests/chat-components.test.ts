import {
  MAX_PENDING_BLOCKS,
  MAX_IN_FLIGHT_BLOCKS,
} from '#client/messages/block-send-queue.js';
import {openBlocks, sealBlocks} from '#client/crypto/message-blocks.js';
import test from 'node:test';
import assert from 'node:assert/strict';
import {KeyExchange} from '#client/key-exchange/key-exchange.js';
import {MessageTransfer} from '#client/messages/message-transfer.js';
import {MessageSendQueue} from '#client/messages/message-send-queue.js';
import type {
  MessageStorage,
  MessageTransport,
} from '#client/messages/message-transfer.js';
import {messageRoom} from '#client/rooms/rooms.js';
import {newKey, derive, fingerprint} from '#client/crypto/diffie-hellman.js';
import {random, utf8} from '#client/crypto/bytes.js';
import {parameters} from './dh-fixture.ts';
import type {
  KeyWorkerRequest,
  MessageWorkerRequest,
  MessageTask,
  WorkerResults,
  KeyRecord,
  Room,
  RoomKeys,
  MessageRecord,
  PartRecord,
  EncryptedMessageFragment,
  RpcReplies,
  RpcRequests,
  Progress,
} from '#client/shared/types.js';

async function keyTask<M extends KeyWorkerRequest>(
  message: M,
  signal?: AbortSignal,
): Promise<WorkerResults[M['op']]> {
  signal?.throwIfAborted();
  const result =
    message.op === 'newKey'
      ? newKey(message.parameters)
      : {
          key: await derive(
            message.privateKey,
            message.peer,
            message.context,
            message.parameters,
          ),
          fingerprint: await fingerprint(
            message.publicKey,
            message.peer,
            message.context,
          ),
        };
  return result as WorkerResults[M['op']];
}
async function messageTask<M extends MessageWorkerRequest>(
  message: M,
  signal?: AbortSignal,
  progress?: Progress,
  onBlock?: (block: EncryptedMessageFragment) => Promise<void>,
): Promise<WorkerResults[M['op']]> {
  signal?.throwIfAborted();
  let result: unknown;
  switch (message.op) {
    case 'sealBlocks': {
      assert.ok(onBlock);
      const stream = sealBlocks(
        message.data,
        message.meta,
        message.key,
        message.config,
        message.address,
        progress,
      );
      for (;;) {
        signal?.throwIfAborted();
        const item = await stream.next();
        if (item.done) {
          result = item.value;
          break;
        }
        await onBlock(item.value);
      }
      break;
    }
    case 'openBlocks':
      result = await openBlocks(
        message.blocks,
        message.key,
        message.config,
        message.expected,
        progress,
      );
      break;
  }
  return result as WorkerResults[M['op']];
}
function room(): Room {
  return {
    id: 'direct',
    a: 'alice',
    b: 'bobby',
    closed: 0,
    algorithm: 'Twofish',
    mode: 'CBC',
    padding: 'PKCS7',
    connected: true,
    peerConnected: true,
    dhModulus: parameters.modulusHex,
    dhGenerator: parameters.generatorHex,
    members: ['alice', 'bobby'].map(login => ({login, publicKey: ''})),
  };
}

function keyTransport(
  r: Room,
  user: string,
  publish: (room: string, publicKey: string) => Promise<void>,
) {
  return {
    parameters: async () => ({
      modulusHex: r.dhModulus,
      generatorHex: r.dhGenerator,
    }),
    peer: async () => {
      const peer = r.members!.find(m => m.login !== user)!;
      return {user: peer.login, publicKey: peer.publicKey || ''};
    },
    publish,
  };
}

await test('Key exchange reuses saved private keys and derives one shared key without message transport', async () => {
  const r = room();
  const exchanges = new Map<string, KeyExchange>();
  const records = new Map<string, Map<string, KeyRecord>>();
  let generated = 0;
  let derived = 0;
  for (const member of r.members!) {
    const stored = new Map<string, KeyRecord>();
    records.set(member.login, stored);
    exchanges.set(
      member.login,
      new KeyExchange(
        member.login,
        {
          load: async id => stored.get(id),
          save: async record => {
            stored.set(record.id, record);
          },
        },
        async (request, signal) => {
          if (request.op === 'newKey') {
            generated++;
          } else {
            derived++;
          }
          return keyTask(request, signal);
        },
        keyTransport(r, member.login, async (id, publicKey) => {
          assert.equal(id, r.id);
          assert.equal(
            stored.get(id)?.publicKey,
            publicKey,
            'publish only after persistence',
          );
          member.publicKey = publicKey;
        }),
      ),
    );
  }
  const alice = exchanges.get('alice')!;
  assert.equal(await alice.prepare(r), null);
  assert.equal(generated, 0, 'state refresh must not create a private key');
  await Promise.all([alice.join(r), alice.join(r)]);
  assert.equal(generated, 1, 'concurrent joins must share one key pair');
  assert.equal(await alice.prepare(r), null, 'wait for other public keys');
  await exchanges.get('bobby')!.join(r);
  const ready = await alice.prepare(r);
  assert.ok(ready);
  assert.deepEqual([...ready.keys.keys()], ['bobby']);
  const bob = await exchanges.get('bobby')!.prepare(r);
  assert.deepEqual(ready.keys.get('bobby')!.key, bob!.keys.get('alice')!.key);
  assert.equal(ready.keys.size, 1);
  assert.equal(bob!.keys.size, 1);
  const before = derived;
  await alice.prepare(r);
  assert.equal(derived, before, 'reuse derived keys for unchanged room state');
  assert.ok(
    !JSON.stringify(ready).includes(
      records.get('alice')!.get(r.id)!.privateKey,
    ),
  );
  const persisted = records.get('alice')!;
  const restored = new KeyExchange(
    'alice',
    {
      load: async id => persisted.get(id),
      save: async () => {
        throw new Error('must not replace persisted key');
      },
    },
    keyTask,
    keyTransport(r, 'alice', async (_id, publicKey) =>
      assert.equal(publicKey, r.members![0].publicKey),
    ),
  );
  await restored.join(r);
  assert.deepEqual(
    (await restored.prepare(r))!.keys.get('bobby')!.key,
    ready.keys.get('bobby')!.key,
  );
});

await test('Aborted key creation never saves or publishes a late result', async () => {
  const controller = new AbortController();
  const exchange = new KeyExchange(
    'alice',
    {
      load: async () => undefined,
      save: async () => assert.fail('aborted key was saved'),
    },
    async request => {
      const result = await keyTask(request);
      controller.abort();
      return result;
    },
    keyTransport(room(), 'alice', async () =>
      assert.fail('aborted key was published'),
    ),
  );
  await assert.rejects(exchange.join(room(), controller.signal), {
    name: 'AbortError',
  });
});

class MemoryMessages implements MessageStorage {
  messages = new Map<string, MessageRecord>();
  fragments = new Map<string, PartRecord>();
  failWrite = false;
  failMessageWrite = false;
  async loadMessage(id: string) {
    return this.messages.get(id);
  }
  async saveMessage(message: MessageRecord) {
    if (this.failMessageWrite) {
      throw new Error('message write failed');
    }
    this.messages.set(message.id, message);
  }
  async parts(messageId?: string) {
    return [...this.fragments.values()].filter(
      part => messageId === undefined || part.messageId === messageId,
    );
  }
  async countParts(messageId: string) {
    return (await this.parts(messageId)).length;
  }
  async savePart(part: PartRecord) {
    if (this.failWrite) {
      throw new Error('disk write failed');
    }
    this.fragments.set(part.id, part);
  }
  async removePart(id: string) {
    this.fragments.delete(id);
  }
}

function messaging() {
  const r = messageRoom(room());
  const pairKeys = new Map([['alice/bobby', random(64)]]);
  const inboxes = new Map<string, EncryptedMessageFragment[]>(
    r.participants.map(user => [user, []]),
  );
  const stores = new Map<string, MemoryMessages>();
  const services = new Map<string, MessageTransfer>();
  const ready = new Map<string, RoomKeys>();
  const cancelled: string[] = [];
  let sends = 0;
  let acks = 0;
  for (const user of r.participants) {
    const storage = new MemoryMessages();
    stores.set(user, storage);
    const transport: MessageTransport = async (route, request, signal) => {
      signal?.throwIfAborted();
      let result: unknown;
      switch (route) {
        case 'room/send': {
          assert.ok('encryptedMessage' in request);
          const send = request as unknown as RpcRequests['room/send'];
          const fragment: EncryptedMessageFragment = {
            v: send.v,
            room: send.room,
            sender: send.user,
            cipher: send.encryptedMessage,
            iv: send.iv,
            delta: send.delta ?? '0'.repeat(32),
            id: send.messageId,
            part: send.part,
            parts: send.parts,
            length: send.length,
            tag: send.tag,
            recipient: send.recipient,
          };
          assert.equal(send.delta, undefined);
          const peer = r.participants.find(login => login !== user)!;
          assert.equal(fragment.recipient, peer);
          assert.equal(fragment.v, 3);
          assert.equal(fragment.cipher.length, 32);
          inboxes.get(peer)!.push(fragment);
          sends++;
          result = {ok: true};
          break;
        }
        case 'room/receive':
          result = {message: inboxes.get(user)![0] ?? null, receipt: user};
          break;
        case 'room/ack': {
          const f = inboxes.get(user)![0];
          const id = f.room + '|' + f.sender + '|' + f.id;
          assert.ok(
            storage.fragments.has(id + '|' + f.part) ||
              storage.messages.has(id),
            'ACK before durable storage',
          );
          inboxes.get(user)!.shift();
          acks++;
          result = {ok: true};
          break;
        }
        case 'room/cancel':
          assert.ok('id' in request);
          cancelled.push((request as RpcRequests['room/cancel']).id);
          result = {ok: true};
          break;
      }
      return result as RpcReplies[typeof route];
    };
    services.set(
      user,
      new MessageTransfer(user, storage, transport, messageTask),
    );
    ready.set(user, {
      room: r.id,
      user,
      keys: new Map(
        r.participants
          .filter(p => p !== user)
          .map(peer => [
            peer,
            {
              key: pairKeys.get([user, peer].sort().join('/'))!,
              fingerprint: 'test',
            },
          ]),
      ),
    });
  }
  return {
    r,
    stores,
    services,
    ready,
    inboxes,
    cancelled,
    counts: () => ({sends, acks}),
  };
}

await test('Queued text and files encrypt, send and reconstruct as separate messages in order', async () => {
  const {r, stores, services, ready, inboxes} = messaging();
  const queue = new MessageSendQueue();
  const contents = [utf8('first'), random(3001), utf8('third')];
  const sent = contents.map((data, index) =>
    queue.enqueue(r.id, String(index), signal =>
      services.get('alice')!.send(
        r,
        ready.get('alice')!,
        data,
        {
          type: index === 1 ? 'file' : 'text',
          name: String(index),
          mime: index === 1 ? 'application/octet-stream' : 'text/plain',
          size: data.length,
        },
        signal,
      ),
    ),
  );
  await Promise.all(sent);
  const groups: string[] = [];
  for (const fragment of inboxes.get('bobby')!) {
    if (groups.at(-1) !== fragment.id) {
      groups.push(fragment.id);
    }
  }
  assert.equal(
    groups.length,
    3,
    'Blocks from different messages must not interleave',
  );
  assert.equal(new Set(groups).size, 3);
  while (inboxes.get('bobby')!.length) {
    await services.get('bobby')!.receive(r, ready.get('bobby')!);
  }
  const received = [...stores.get('bobby')!.messages.values()];
  assert.deepEqual(
    received.map(record => record.meta.name),
    ['0', '1', '2'],
  );
  for (const [index, record] of received.entries()) {
    assert.deepEqual(
      new Uint8Array(await record.blob.arrayBuffer()),
      contents[index],
    );
  }
});

await test('Message transfer sends numbered 16-byte ciphertext blocks and assembles out of order', async () => {
  const {r, stores, services, ready, counts, inboxes} = messaging();
  const data = random(70001);
  const meta = {
    type: 'file' as const,
    name: 'file.bin',
    mime: 'application/octet-stream',
    size: data.length,
  };
  let progress = 0;
  await services
    .get('alice')!
    .send(r, ready.get('alice')!, data, meta, undefined, event => {
      if (event.type === 'send') {
        progress = event.value;
      }
    });
  const blockCount = inboxes.get('bobby')!.length;
  assert.ok(blockCount > 513);
  assert.deepEqual(
    inboxes.get('bobby')!.map(block => block.part),
    Array.from({length: blockCount}, (_, i) => i),
  );
  inboxes.get('bobby')!.reverse();
  // Duplicate delivery must be idempotent and must not complete the message early.
  inboxes.get('bobby')!.unshift(inboxes.get('bobby')![0]);
  assert.equal(counts().sends, blockCount);
  assert.equal(progress, 1);
  const decryptProgress: number[] = [];
  const receiveProgress: number[] = [];
  for (const user of ['bobby']) {
    for (let i = 0; i < blockCount + 1; i++) {
      assert.ok(
        await services
          .get(user)!
          .receive(r, ready.get(user)!, undefined, event => {
            if (event.type === 'decrypt') {
              decryptProgress.push(event.value);
            } else {
              receiveProgress.push(event.value);
            }
          }),
      );
    }
    const message = [...stores.get(user)!.messages.values()][0];
    assert.deepEqual(new Uint8Array(await message.blob.arrayBuffer()), data);
    assert.equal(stores.get(user)!.fragments.size, 0);
  }
  assert.equal(counts().acks, blockCount + 1);
  assert.equal(receiveProgress[0], 1 / blockCount);
  assert.equal(
    receiveProgress[1],
    receiveProgress[0],
    'duplicate must not advance progress',
  );
  assert.equal(receiveProgress.at(-1), 1);
  assert.deepEqual(
    receiveProgress,
    [...receiveProgress].sort((a, b) => a - b),
  );
  assert.equal(decryptProgress[0], 0);
  assert.equal(decryptProgress.at(-1), 1);
  assert.ok(decryptProgress.some(value => value > 0 && value < 1));
  assert.deepEqual(
    decryptProgress,
    [...decryptProgress].sort((a, b) => a - b),
  );
});

await test('Receiver assembles several interleaved messages and keeps receiving after the first', async () => {
  const {r, stores, services, ready, inboxes, counts} = messaging();
  const payloads = [utf8('first'), random(300), utf8('third')];
  for (const [index, data] of payloads.entries()) {
    await services.get('alice')!.send(r, ready.get('alice')!, data, {
      type: 'file',
      name: String(index),
      mime: 'application/octet-stream',
      size: data.length,
    });
  }
  inboxes.get('bobby')!.sort((a, b) => a.part - b.part);
  let firstCompleted = false;
  while (await services.get('bobby')!.receive(r, ready.get('bobby')!)) {
    if (stores.get('bobby')!.messages.size === 1) {
      firstCompleted = true;
    }
  }
  assert.ok(firstCompleted);
  const messages = [...stores.get('bobby')!.messages.values()].sort(
    (a, b) => Number(a.meta.name) - Number(b.meta.name),
  );
  assert.equal(messages.length, payloads.length);
  for (const [index, message] of messages.entries()) {
    assert.deepEqual(
      new Uint8Array(await message.blob.arrayBuffer()),
      payloads[index],
    );
  }
  assert.equal(counts().acks, counts().sends);
  assert.equal(stores.get('bobby')!.fragments.size, 0);
});

await test('Failed local storage leaves message unacknowledged and recoverable', async () => {
  const {r, stores, services, ready, counts} = messaging();
  const data = random(20);
  await services.get('alice')!.send(r, ready.get('alice')!, data, {
    type: 'file',
    name: 'x',
    mime: 'x',
    size: data.length,
  });
  const bobby = services.get('bobby')!;
  stores.get('bobby')!.failWrite = true;
  await assert.rejects(
    bobby.receive(r, ready.get('bobby')!),
    /disk write failed/,
  );
  assert.equal(counts().acks, 0);
  stores.get('bobby')!.failWrite = false;
  assert.ok(await bobby.receive(r, ready.get('bobby')!));
  assert.equal(counts().acks, 1);
  while (await bobby.receive(r, ready.get('bobby')!)) {
    // Drain every numbered block before checking the assembled message.
  }
  assert.equal(stores.get('bobby')!.messages.size, 1);
});

await test('Cancelling a transfer stops all fragment tasks without recording a sent message', async () => {
  const {r, stores, services, ready, counts, cancelled} = messaging();
  const controller = new AbortController();
  const data = random(70001);
  await assert.rejects(
    services
      .get('alice')!
      .send(
        r,
        ready.get('alice')!,
        data,
        {type: 'file', name: 'x', mime: 'x', size: data.length},
        controller.signal,
        event => {
          if (event.type === 'send') {
            controller.abort();
          }
        },
      ),
    {name: 'AbortError'},
  );
  const settled = counts().sends;
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(counts().sends, settled);
  assert.ok(settled <= MAX_IN_FLIGHT_BLOCKS);
  assert.equal(cancelled.length, 1);
  assert.equal(stores.get('alice')!.messages.size, 0);
});

await test('Key exchange rejects groups and outsiders before saving or publishing keys', async () => {
  const exchange = new KeyExchange(
    'alice',
    {
      load: async () => assert.fail('must not access keys'),
      save: async () => assert.fail('must not save keys'),
    },
    async () => assert.fail('must not generate keys'),
    keyTransport(room(), 'alice', async () =>
      assert.fail('must not publish keys'),
    ),
  );
  const group = room();
  group.members!.push({login: 'carol'});
  for (const action of ['join', 'prepare'] as const) {
    await assert.rejects(exchange[action](group), /ровно на двух/);
    await assert.rejects(
      exchange[action]({
        ...room(),
        a: 'carol',
        members: [{login: 'carol'}, {login: 'bobby'}],
      }),
      /не участник/,
    );
  }
  assert.throws(() => messageRoom(group), /ровно на двух/);
});

await test('Message transfer rejects a third participant before sending or receiving', async () => {
  const {r, services, ready, counts} = messaging();
  const group = {...r, participants: [...r.participants, 'carol']};
  await assert.rejects(
    services.get('alice')!.send(group, ready.get('alice')!, random(1), {
      type: 'file',
      name: 'x',
      mime: 'x',
      size: 1,
    }),
    /ровно на двух/,
  );
  await assert.rejects(
    services.get('alice')!.receive(group, ready.get('alice')!),
    /ровно на двух/,
  );
  assert.deepEqual(counts(), {sends: 0, acks: 0});
});

await test('Lost send response retries identical ciphertext and messageId without cancelling accepted data', async () => {
  const {r, stores, ready} = messaging();
  const requests: RpcRequests['room/send'][] = [];
  const transport: MessageTransport = async (route, request) => {
    assert.equal(route, 'room/send');
    requests.push(structuredClone(request) as RpcRequests['room/send']);
    if (requests.length === 1) {
      throw new TypeError('response lost');
    }
    return {ok: true} as RpcReplies[typeof route];
  };
  const service = new MessageTransfer(
    'alice',
    stores.get('alice')!,
    transport,
    messageTask,
  );
  const data = utf8('retry');
  await service.send(r, ready.get('alice')!, data, {
    type: 'text',
    name: '',
    mime: 'text/plain',
    size: data.length,
  });
  assert.ok(requests.length > 2);
  const retried = requests.filter(request => request.part === requests[0].part);
  assert.equal(retried.length, 2);
  assert.deepEqual(retried[0], retried[1]);
  assert.equal(stores.get('alice')!.messages.size, 1);
});

await test('An uncertain send failure does not cancel the durable server outbox', async () => {
  const {r, stores, ready} = messaging();
  const attempts = new Map<number, number>();
  const transport: MessageTransport = async (route, request) => {
    assert.equal(
      route,
      'room/send',
      'network failure must not trigger cancellation',
    );
    const {part} = request as RpcRequests['room/send'];
    attempts.set(part, (attempts.get(part) ?? 0) + 1);
    throw new TypeError('offline');
  };
  const service = new MessageTransfer(
    'alice',
    stores.get('alice')!,
    transport,
    messageTask,
  );
  const data = utf8('retry');
  await assert.rejects(
    service.send(r, ready.get('alice')!, data, {
      type: 'text',
      name: '',
      mime: 'text/plain',
      size: data.length,
    }),
    /offline/,
  );
  assert.ok([...attempts.values()].some(count => count === 3));
  assert.ok([...attempts.values()].every(count => count <= 3));
  assert.ok(attempts.size <= MAX_IN_FLIGHT_BLOCKS);
});

function completionGate() {
  let resolve!: () => void;
  const promise = new Promise<void>(done => {
    resolve = done;
  });
  return {promise, resolve};
}

for (const failFirst of [false, true]) {
  await test(`Parallel sends finish out of order and wait for the first block (${failFirst ? 'failure' : 'success'})`, async () => {
    const {r, stores, ready} = messaging();
    const first = completionGate();
    const last = completionGate();
    const completed: number[] = [];
    const progress: number[] = [];
    let parts = 0;
    let active = 0;
    let peak = 0;
    const transport: MessageTransport = async (route, request) => {
      assert.equal(route, 'room/send');
      const block = request as RpcRequests['room/send'];
      parts = block.parts;
      peak = Math.max(peak, ++active);
      try {
        if (block.part === 0) {
          await first.promise;
          if (failFirst) {
            throw new Error('first block failed');
          }
        }
        completed.push(block.part);
        if (block.part === block.parts - 1) {
          last.resolve();
        }
        return {ok: true} as RpcReplies[typeof route];
      } finally {
        active--;
      }
    };
    const service = new MessageTransfer(
      'alice',
      stores.get('alice')!,
      transport,
      messageTask,
    );
    const data = random(1024);
    const sending = service.send(
      r,
      ready.get('alice')!,
      data,
      {
        type: 'file',
        name: 'parallel.bin',
        mime: 'application/octet-stream',
        size: data.length,
      },
      undefined,
      event => {
        if (event.type === 'send') {
          progress.push(event.value);
        }
      },
    );
    const result = failFirst
      ? assert.rejects(sending, /first block failed/)
      : sending;
    await last.promise;
    await new Promise(resolve => setImmediate(resolve));
    assert.ok(peak > 1 && peak <= MAX_IN_FLIGHT_BLOCKS);
    assert.equal(completed.length, parts - 1);
    assert.ok(!completed.includes(0));
    assert.equal(progress.at(-1), (parts - 1) / parts);
    assert.equal(stores.get('alice')!.messages.size, 0);
    first.resolve();
    await result;
    assert.equal(stores.get('alice')!.messages.size, failFirst ? 0 : 1);
    assert.deepEqual(
      progress,
      [...progress].sort((a, b) => a - b),
    );
    assert.equal(progress.at(-1), failFirst ? (parts - 1) / parts : 1);
    assert.equal(active, 0);
  });
}

await test('Encryption overlaps a stalled send, stays bounded and drains before success', async () => {
  const {r, stores, ready} = messaging();
  let encrypted = 0;
  let sent = 0;
  let completed = 0;
  const firstSend = completionGate();
  const queueFull = completionGate();
  const lastStarted = completionGate();
  const lastSend = completionGate();
  const transport: MessageTransport = async (route, request) => {
    assert.equal(route, 'room/send');
    assert.ok('part' in request);
    const send = request as unknown as RpcRequests['room/send'];
    sent++;
    if (send.part === 0) {
      assert.equal(
        encrypted,
        1,
        'first block must be sent without accumulating a batch',
      );
    }
    if (send.part < MAX_IN_FLIGHT_BLOCKS) {
      await firstSend.promise;
    }
    if (send.part === send.parts - 1) {
      lastStarted.resolve();
      await lastSend.promise;
    }
    assert.ok(encrypted <= completed + MAX_PENDING_BLOCKS);
    completed++;
    return {ok: true} as RpcReplies[typeof route];
  };
  const compute: MessageTask = (request, signal, progress, onBlock) => {
    assert.equal(request.op, 'sealBlocks');
    return messageTask(
      request,
      signal,
      value => {
        encrypted++;
        if (encrypted === MAX_PENDING_BLOCKS) {
          queueFull.resolve();
        }
        progress?.(value);
      },
      onBlock,
    );
  };
  const service = new MessageTransfer(
    'alice',
    stores.get('alice')!,
    transport,
    compute,
  );
  const data = random(16 * MAX_PENDING_BLOCKS * 3);
  const sending = service.send(r, ready.get('alice')!, data, {
    type: 'file',
    name: 'x',
    mime: 'x',
    size: data.length,
  });
  await queueFull.promise;
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(
    sent,
    MAX_IN_FLIGHT_BLOCKS,
    'network concurrency must stay bounded',
  );
  assert.equal(
    encrypted,
    MAX_PENDING_BLOCKS,
    'encryption must pause when the queue is full',
  );
  assert.equal(stores.get('alice')!.messages.size, 0);
  firstSend.resolve();
  await lastStarted.promise;
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(encrypted, sent);
  assert.equal(
    stores.get('alice')!.messages.size,
    0,
    'success must wait for the queue to drain',
  );
  lastSend.resolve();
  await sending;
  assert.ok(sent > MAX_PENDING_BLOCKS);
  assert.equal(encrypted, completed);
  assert.equal(stores.get('alice')!.messages.size, 1);
});

await test('Cancelling a full queue stops the worker and prevents buffered blocks from being sent', async () => {
  const {r, stores, ready} = messaging();
  const controller = new AbortController();
  const full = completionGate();
  let encrypted = 0;
  let sends = 0;
  let cancelled = 0;
  const transport: MessageTransport = async (route, _request, signal) => {
    if (route === 'room/cancel') {
      cancelled++;
      return {ok: true} as RpcReplies[typeof route];
    }
    assert.equal(route, 'room/send');
    sends++;
    await new Promise<void>((_resolve, reject) => {
      signal!.addEventListener('abort', () => reject(signal!.reason), {
        once: true,
      });
    });
    throw new Error('unreachable');
  };
  const compute: MessageTask = (request, signal, progress, onBlock) =>
    messageTask(
      request,
      signal,
      value => {
        if (++encrypted === MAX_PENDING_BLOCKS) {
          full.resolve();
        }
        progress?.(value);
      },
      onBlock,
    );
  const service = new MessageTransfer(
    'alice',
    stores.get('alice')!,
    transport,
    compute,
  );
  const data = random(16 * MAX_PENDING_BLOCKS * 3);
  const sending = service.send(
    r,
    ready.get('alice')!,
    data,
    {type: 'file', name: 'x', mime: 'x', size: data.length},
    controller.signal,
  );
  const rejected = assert.rejects(sending, {name: 'AbortError'});
  await full.promise;
  controller.abort();
  await rejected;
  assert.equal(sends, MAX_IN_FLIGHT_BLOCKS);
  assert.equal(cancelled, 1);
  assert.equal(encrypted, MAX_PENDING_BLOCKS);
  assert.equal(stores.get('alice')!.messages.size, 0);
});

await test('Final ACK waits for message persistence; saved ciphertext can be restored after restart', async () => {
  const {r, stores, services, ready, counts} = messaging();
  const data = random(70);
  await services.get('alice')!.send(r, ready.get('alice')!, data, {
    type: 'file',
    name: 'x',
    mime: 'x',
    size: data.length,
  });
  const storage = stores.get('bobby')!;
  storage.failMessageWrite = true;
  await assert.rejects(async () => {
    while (await services.get('bobby')!.receive(r, ready.get('bobby')!)) {
      // Receive until storing the completed message fails.
    }
  }, /message write failed/);
  assert.equal(counts().acks, counts().sends - 1);
  storage.failMessageWrite = false;
  const restored = new MessageTransfer(
    'bobby',
    storage,
    async () => assert.fail('restore must not access the network'),
    messageTask,
  );
  const decryptProgress: number[] = [];
  await restored.restoreHistory(
    {room: r, ready: ready.get('bobby')!},
    undefined,
    event => {
      if (event.type === 'decrypt') {
        decryptProgress.push(event.value);
      }
    },
  );
  assert.equal(decryptProgress[0], 0);
  assert.equal(decryptProgress.at(-1), 1);
  assert.deepEqual(
    new Uint8Array(await [...storage.messages.values()][0].blob.arrayBuffer()),
    data,
  );
  await services.get('bobby')!.receive(r, ready.get('bobby')!);
  assert.equal(counts().acks, counts().sends);
});
