import {parameters} from './dh-fixture.ts';
import {
  deserializeError,
  ValidationError,
  IntegrityError,
} from '#client/shared/errors.js';
import type {
  WorkerRequest,
  WorkerResults,
  WorkerReply,
  CipherConfig,
  FileMetadata,
  EncryptedMessageFragment,
} from '#client/shared/types.js';
import test from 'node:test';
import assert from 'node:assert/strict';
import {Worker} from 'node:worker_threads';
import {random, equal} from '#client/crypto/bytes.js';
function task<M extends WorkerRequest>(
  message: M,
  kind: 'key' | 'message' = message.op === 'newKey' || message.op === 'derive'
    ? 'key'
    : 'message',
  onBlock?: (block: EncryptedMessageFragment) => Promise<void>,
): Promise<WorkerResults[M['op']]> {
  return new Promise((resolve, reject) => {
    const worker = new Worker(new URL('./worker-harness.ts', import.meta.url), {
      workerData: kind,
    });
    worker.on('error', reject);
    worker.on('message', (message: WorkerReply) => {
      if ('block' in message) {
        if (!onBlock) {
          void worker.terminate();
          reject(new Error('Unexpected block'));
          return;
        }
        onBlock(message.block)
          .then(() => worker.postMessage({continue: true}))
          .catch(error => {
            void worker.terminate();
            reject(error);
          });
        return;
      }
      if ('progress' in message) {
        return;
      }
      void worker.terminate();
      if ('error' in message) {
        reject(deserializeError(message.error));
      } else {
        resolve(message.result as WorkerResults[M['op']]);
      }
    });
    worker.postMessage(message);
  });
}
await test('Browser worker module: DH and parallel encrypted fragments', async () => {
  const [a, b] = await Promise.all([
    task({op: 'newKey', parameters}),
    task({op: 'newKey', parameters}),
  ]);
  const [ka, kb] = await Promise.all([
    task({op: 'derive', parameters, ...a, peer: b.publicKey, context: 'test'}),
    task({op: 'derive', parameters, ...b, peer: a.publicKey, context: 'test'}),
  ]);
  assert.ok(equal(ka.key, kb.key));
  assert.equal(ka.fingerprint, kb.fingerprint);
  const config: CipherConfig = {
    algorithm: 'MAGENTA',
    mode: 'RandomDelta',
    padding: 'ISO10126',
  };
  const data = random(123);
  const meta: FileMetadata = {
    name: 'data.bin',
    mime: 'application/octet-stream',
    type: 'file',
    size: 123,
  };
  const address = {
    room: 'a'.repeat(32),
    sender: 'alice',
    recipient: 'bobby',
    id: 'b'.repeat(32),
    part: 0,
    parts: 1,
  };
  const encrypted: EncryptedMessageFragment[] = [];
  await task(
    {
      op: 'sealBlocks',
      key: ka.key,
      config,
      data,
      meta,
      address,
    },
    'message',
    async block => {
      encrypted.push(block);
    },
  );
  const result = await task({
    op: 'openBlocks',
    blocks: encrypted,
    key: kb.key,
    config,
    expected: address,
  });
  assert.ok(equal(result.data, data));
  await assert.rejects(
    task({
      op: 'openBlocks',
      blocks: [{...encrypted[0], tag: '00'.repeat(32)}, ...encrypted.slice(1)],
      key: kb.key,
      config,
      expected: address,
    }),
    IntegrityError,
  );
  // Exercise malformed input crossing the worker boundary.
  await assert.rejects(
    Reflect.apply(task, undefined, [{op: 'unknown'}]) as Promise<unknown>,
    ValidationError,
  );
});

await test('Worker preserves DH validation errors', async () => {
  await assert.rejects(
    task({
      op: 'derive',
      parameters,
      privateKey: '02',
      publicKey: '00',
      peer: 'invalid',
      context: 'test',
    }),
    ValidationError,
  );
});

await test('Key and message workers reject operations belonging to the other component', async () => {
  await assert.rejects(
    task({op: 'newKey', parameters}, 'message'),
    ValidationError,
  );
  await assert.rejects(
    task(
      {
        op: 'sealBlocks',
        data: random(1),
        key: random(64),
        meta: {type: 'file', name: 'x', mime: 'x', size: 1},
        config: {algorithm: 'Twofish', mode: 'CBC', padding: 'PKCS7'},
        address: {
          room: 'room',
          sender: 'alice',
          recipient: 'bobby',
          id: 'id',
          part: 0,
          parts: 1,
        },
      },
      'key',
    ),
    ValidationError,
  );
});

await test('Streaming worker encrypts only one block until the sender allows the next', async () => {
  const data = random(80);
  const key = random(64);
  const config: CipherConfig = {
    algorithm: 'Twofish',
    mode: 'PCBC',
    padding: 'PKCS7',
  };
  const address = {
    room: 'room',
    sender: 'alice',
    recipient: 'bobby',
    id: 'a'.repeat(32),
    part: 0,
    parts: 1,
  };
  const blocks: EncryptedMessageFragment[] = [];
  let sending = false;
  const result = await task(
    {
      op: 'sealBlocks',
      data,
      key,
      config,
      meta: {type: 'file', name: 'stream', mime: 'x', size: data.length},
      address,
    },
    'message',
    async block => {
      assert.equal(
        sending,
        false,
        'next block arrived before the current send completed',
      );
      sending = true;
      assert.equal(block.part, blocks.length);
      assert.equal(block.cipher.length, 32);
      blocks.push(block);
      await new Promise(resolve => setTimeout(resolve, 5));
      sending = false;
    },
  );
  assert.equal(result.parts, blocks.length);
  const opened = await task({
    op: 'openBlocks',
    blocks,
    key,
    config,
    expected: address,
  });
  assert.deepEqual(opened.data, data);
});
