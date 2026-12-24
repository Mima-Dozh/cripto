import test from 'node:test';
import assert from 'node:assert/strict';
import {Worker} from 'node:worker_threads';
import {random, unhex} from '#client/crypto/bytes.js';
import {MODES, PADDINGS, pad, transform} from '#client/crypto/modes.js';
import {
  canParallelize,
  independentBlockTransform,
} from '#client/crypto/independent-blocks.js';
import {openBlocks, sealBlocks} from '#client/crypto/message-blocks.js';
import {
  BlockWorkerPool,
  blockWorkerCount,
} from '#client/workers/block-worker-pool.js';
import {MessageClient} from '#client/workers/message-client.js';
import {
  BlockSendQueue,
  MAX_PENDING_BLOCKS,
  MAX_IN_FLIGHT_BLOCKS,
} from '#client/messages/block-send-queue.js';
import type {
  BlockWorkerPort,
  BlockWorkerReply,
  BlockWorkerRequest,
} from '#client/workers/block-protocol.js';
import type {
  CipherConfig,
  EncryptedMessageFragment,
  MessageWorkerRequest,
} from '#client/shared/types.js';

function deferred<T = void>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>(done => {
    resolve = done;
  });
  return {promise, resolve};
}

class Thread implements BlockWorkerPort {
  onmessage: BlockWorkerPort['onmessage'] = null;
  onerror: BlockWorkerPort['onerror'] = null;
  onmessageerror: BlockWorkerPort['onmessageerror'] = null;
  terminated = false;
  readonly jobs: number[] = [];
  readonly worker = new Worker(
    new URL('./worker-harness.ts', import.meta.url),
    {workerData: 'block'},
  );
  constructor(
    deliver: (reply: BlockWorkerReply, send: () => void) => void = (_, send) =>
      send(),
  ) {
    this.worker.on('message', (data: BlockWorkerReply) => {
      deliver(data, () =>
        this.onmessage?.(new MessageEvent('message', {data})),
      );
    });
    this.worker.on('error', error =>
      this.onerror?.({message: error.message} as ErrorEvent),
    );
    this.worker.on('exit', code => {
      if (!this.terminated) {
        this.onerror?.({
          message: `Unexpected worker exit: ${code}`,
        } as ErrorEvent);
      }
    });
  }
  postMessage(message: BlockWorkerRequest) {
    if (message.op === 'block') {
      this.jobs.push(message.index);
    }
    this.worker.postMessage(message);
  }
  terminate() {
    this.terminated = true;
    void this.worker.terminate();
  }
}

const address = {
  room: 'room',
  sender: 'alice',
  recipient: 'bobby',
  id: 'a'.repeat(32),
  part: 0,
  parts: 1,
};
function request(
  config: CipherConfig,
  size = 257,
): Extract<MessageWorkerRequest, {op: 'sealBlocks'}> {
  return {
    op: 'sealBlocks',
    config,
    address,
    data: random(size),
    key: random(64),
    meta: {type: 'file', name: 'блок.bin', mime: 'x', size},
  };
}
function client(
  threads: Thread[],
  deliver?: ConstructorParameters<typeof Thread>[0],
) {
  return new MessageClient(signal => ({
    signal,
    create: (key, options, decrypt) =>
      new BlockWorkerPool(
        key,
        options,
        decrypt,
        signal,
        () => {
          const thread = new Thread(deliver);
          threads.push(thread);
          return thread;
        },
        4,
      ),
  }));
}

await test('Independent transforms match sequential modes, padding and 128-bit counter wraparound', () => {
  for (const algorithm of ['Twofish', 'MAGENTA'] as const) {
    const key = random(32);
    for (const mode of MODES) {
      for (const padding of PADDINGS) {
        for (const size of [0, 1, 16, 33, 513]) {
          const data = random(size);
          const options = {
            algorithm,
            mode,
            padding,
            iv: new Uint8Array(16).fill(255),
            delta: new Uint8Array(16).fill(255),
            length: size,
          };
          // Reuse the same padding bytes, including random ISO10126 bytes.
          const padded = pad(data, padding);
          const encrypted = transform(padded, key, {
            ...options,
            padding: 'Zeros',
          });
          if (canParallelize(mode)) {
            const encode = independentBlockTransform(key, options);
            for (let index = padded.length / 16 - 1; index >= 0; index--) {
              assert.deepEqual(
                encode(index, padded.slice(index * 16, index * 16 + 16)),
                encrypted.slice(index * 16, index * 16 + 16),
              );
            }
          }
          if (canParallelize(mode, true)) {
            const decode = independentBlockTransform(key, options, true);
            for (let index = encrypted.length / 16 - 1; index >= 0; index--) {
              assert.deepEqual(
                decode(
                  index,
                  encrypted.slice(index * 16, index * 16 + 16),
                  index
                    ? encrypted.slice(index * 16 - 16, index * 16)
                    : undefined,
                ),
                padded.slice(index * 16, index * 16 + 16),
              );
            }
          }
        }
      }
    }
  }
  assert.equal(blockWorkerCount(128), 4);
  assert.equal(blockWorkerCount(0), 1);
  assert.equal(blockWorkerCount(NaN), 2);
});

await test(
  'Real worker pool encrypts and decrypts both ciphers, with serial interoperability and ordered output',
  {timeout: 30000},
  async () => {
    for (const algorithm of ['MAGENTA', 'Twofish'] as const) {
      for (const mode of MODES.filter(mode => canParallelize(mode, true))) {
        const threads: Thread[] = [];
        const messages = client(threads);
        const input = request({algorithm, mode, padding: 'ISO10126'});
        const blocks: EncryptedMessageFragment[] = [];
        const progress: number[] = [];
        if (canParallelize(mode)) {
          const result = await messages.run(
            input,
            undefined,
            value => progress.push(value),
            async block => {
              assert.equal(block.part, blocks.length);
              blocks.push(block);
            },
          );
          assert.equal(result.parts, blocks.length);
          assert.equal(progress.at(-1), 1);
          assert.ok(
            progress.every(
              (value, index) => !index || value >= progress[index - 1],
            ),
          );
          assert.ok(
            threads.slice(0, 4).every(thread => thread.jobs.length > 0),
          );
        } else {
          for await (const block of sealBlocks(
            input.data,
            input.meta,
            input.key,
            input.config,
            address,
          )) {
            blocks.push(block);
          }
        }
        const serial = await openBlocks(
          blocks,
          input.key,
          input.config,
          address,
        );
        assert.deepEqual(serial.data, input.data);
        progress.length = 0;
        const opened = await messages.run(
          {
            op: 'openBlocks',
            blocks: [...blocks].reverse(),
            key: input.key,
            config: input.config,
            expected: address,
          },
          undefined,
          value => progress.push(value),
        );
        assert.deepEqual(opened, serial);
        assert.equal(progress.at(-1), 1);
        assert.ok(progress.length > 1);
        assert.ok(
          progress.every(
            (value, index) => !index || value >= progress[index - 1],
          ),
        );
        assert.ok(threads.every(thread => thread.terminated));
        const before = threads.length;
        await assert.rejects(
          messages.run({
            op: 'openBlocks',
            blocks: [{...blocks[0], tag: '00'.repeat(32)}, ...blocks.slice(1)],
            key: input.key,
            config: input.config,
            expected: address,
          }),
        );
        assert.equal(
          threads.length,
          before,
          'authentication must finish before decrypt workers start',
        );
      }
    }
  },
);

await test(
  'A delayed first worker preserves order, bounded lookahead and overlap with a stalled send',
  {timeout: 10000},
  async () => {
    const threads: Thread[] = [];
    const laterFinished = deferred();
    const firstResult = deferred<() => void>();
    const messages = client(threads, (reply, send) => {
      if ('index' in reply && reply.index === 0) {
        firstResult.resolve(send);
      } else {
        laterFinished.resolve();
        send();
      }
    });
    const input = request(
      {algorithm: 'Twofish', mode: 'CTR', padding: 'PKCS7'},
      4096,
    );
    const stalled = deferred();
    const full = deferred();
    const controller = new AbortController();
    const sent: number[] = [];
    const queued: number[] = [];
    const queue = new BlockSendQueue(async block => {
      sent.push(block.part);
      if (block.part < MAX_IN_FLIGHT_BLOCKS) {
        await stalled.promise;
      }
    }, controller);
    const operation = messages.run(
      input,
      controller.signal,
      undefined,
      async block => {
        queued.push(block.part);
        const accepted = queue.enqueue(block);
        if (queued.length === MAX_PENDING_BLOCKS) {
          full.resolve();
        }
        await accepted;
      },
    );
    await laterFinished.promise;
    assert.equal(queued.length, 0, 'later results must not overtake part zero');
    (await firstResult.promise)();
    await full.promise;
    assert.deepEqual(
      sent,
      Array.from({length: MAX_IN_FLIGHT_BLOCKS}, (_, i) => i),
    );
    assert.deepEqual(
      queued,
      Array.from({length: MAX_PENDING_BLOCKS}, (_, i) => i),
    );
    const jobs = threads.reduce((sum, thread) => sum + thread.jobs.length, 0);
    assert.equal(
      jobs,
      MAX_PENDING_BLOCKS + 3,
      'bounded window includes the block being handed to the queue',
    );
    stalled.resolve();
    const result = await operation;
    await queue.drain();
    assert.equal(sent.length, result.parts);
    assert.deepEqual(
      sent,
      Array.from({length: result.parts}, (_, i) => i),
    );
    assert.ok(threads.every(thread => thread.terminated));
  },
);

await test(
  'Abort stops every worker even while the block consumer is stalled',
  {timeout: 10000},
  async () => {
    const threads: Thread[] = [];
    const messages = client(threads);
    const input = request({
      algorithm: 'MAGENTA',
      mode: 'RandomDelta',
      padding: 'PKCS7',
    });
    const controller = new AbortController();
    const received = deferred();
    const stalled = deferred();
    let count = 0;
    const operation = messages.run(
      input,
      controller.signal,
      undefined,
      async () => {
        count++;
        received.resolve();
        await stalled.promise;
      },
    );
    await received.promise;
    controller.abort();
    await assert.rejects(operation, {name: 'AbortError'});
    assert.equal(count, 1);
    assert.equal(threads.length, 4);
    assert.ok(threads.every(thread => thread.terminated));
    stalled.resolve();
    const before = threads.length;
    await assert.rejects(
      messages.run(input, controller.signal, undefined, async () => {}),
      {name: 'AbortError'},
    );
    assert.equal(threads.length, before);
  },
);

await test(
  'Worker failure rejects outstanding jobs and terminates the whole pool',
  {timeout: 10000},
  async () => {
    const threads: Thread[] = [];
    const pool = new BlockWorkerPool(
      random(32),
      {
        algorithm: 'Twofish',
        mode: 'CTR',
        padding: 'PKCS7',
        iv: unhex('ff'.repeat(16)),
      },
      false,
      undefined,
      () => {
        const thread = new Thread((_, send) => {
          if (threads[0] === thread) {
            send();
          }
        });
        threads.push(thread);
        return thread;
      },
      4,
    );
    const results = await Promise.allSettled(
      Array.from({length: 4}, (_, index) =>
        pool.transform(index, new Uint8Array(index === 0 ? 15 : 16)),
      ),
    );
    assert.ok(results.every(result => result.status === 'rejected'));
    assert.ok(threads.every(thread => thread.terminated));
    await assert.rejects(pool.transform(5, random(16)));
  },
);

await test(
  'Consumer errors release all workers',
  {timeout: 10000},
  async () => {
    const threads: Thread[] = [];
    const messages = client(threads);
    const error = new Error('Send failed');
    await assert.rejects(
      messages.run(
        request({algorithm: 'Twofish', mode: 'ECB', padding: 'Zeros'}, 0),
        undefined,
        undefined,
        async () => {
          throw error;
        },
      ),
      error,
    );
    assert.ok(threads.every(thread => thread.terminated));
  },
);

await test(
  'Cancellation during decryption stops progress and releases the pool',
  {timeout: 10000},
  async () => {
    const input = request({
      algorithm: 'Twofish',
      mode: 'CBC',
      padding: 'PKCS7',
    });
    const blocks: EncryptedMessageFragment[] = [];
    for await (const block of sealBlocks(
      input.data,
      input.meta,
      input.key,
      input.config,
      address,
    )) {
      blocks.push(block);
    }
    const threads: Thread[] = [];
    const messages = client(threads);
    const controller = new AbortController();
    const progress: number[] = [];
    await assert.rejects(
      messages.run(
        {
          op: 'openBlocks',
          blocks,
          key: input.key,
          config: input.config,
          expected: address,
        },
        controller.signal,
        value => {
          progress.push(value);
          controller.abort();
        },
      ),
      {name: 'AbortError'},
    );
    assert.equal(progress.length, 1);
    assert.ok(progress[0] < 1);
    assert.equal(threads.length, 4);
    assert.ok(threads.every(thread => thread.terminated));
  },
);

await test('Worker startup failure cleans up workers already created', () => {
  const threads: Thread[] = [];
  const failure = new Error('Worker creation failed');
  assert.throws(
    () =>
      new BlockWorkerPool(
        random(32),
        {algorithm: 'Twofish', mode: 'ECB', padding: 'Zeros', iv: random(16)},
        false,
        undefined,
        () => {
          if (threads.length === 2) {
            throw failure;
          }
          const thread = new Thread();
          threads.push(thread);
          return thread;
        },
        4,
      ),
    failure,
  );
  assert.equal(threads.length, 2);
  assert.ok(threads.every(thread => thread.terminated));
});
