import test from 'node:test';
import assert from 'node:assert/strict';
import {
  sealBlocks,
  openBlocks,
  verifyBlock,
} from '#client/crypto/message-blocks.js';
import {random} from '#client/crypto/bytes.js';
import {MODES, PADDINGS} from '#client/crypto/modes.js';
import type {CipherConfig} from '#client/shared/types.js';

await test('16-byte ciphertext blocks preserve every cipher, mode and padding, including empty messages', async () => {
  const key = random(64);
  const address = {
    room: 'room',
    sender: 'alice',
    recipient: 'bobby',
    id: 'a'.repeat(32),
    part: 0,
    parts: 1,
  };
  for (const algorithm of ['MAGENTA', 'Twofish'] as const) {
    for (const mode of MODES) {
      for (const padding of PADDINGS) {
        for (const size of [0, 1, 16, 33]) {
          const data = random(size);
          const meta = {
            type: 'file' as const,
            name: 'блок.bin',
            mime: 'x',
            size,
          };
          const config = {algorithm, mode, padding};
          const blocks = [];
          for await (const block of sealBlocks(
            data,
            meta,
            key,
            config,
            address,
          )) {
            blocks.push(block);
          }
          assert.ok(blocks.every(block => block.cipher.length === 32));

          const opened = await openBlocks(
            blocks.reverse(),
            key,
            config,
            address,
          );
          assert.deepEqual(opened.data, data);
          assert.deepEqual(opened.meta, meta);
        }
      }
    }
  }
});

await test('Block authentication rejects changed numbers, ciphertext, recipients, missing and mixed blocks', async () => {
  const key = random(64);
  const address = {
    room: 'room',
    sender: 'alice',
    recipient: 'bobby',
    id: 'a'.repeat(32),
    part: 0,
    parts: 1,
  };
  const config: CipherConfig = {
    algorithm: 'Twofish',
    mode: 'CBC',
    padding: 'PKCS7',
  };
  const blocks = [];
  for await (const block of sealBlocks(
    random(40),
    {type: 'file', name: 'x', mime: 'x', size: 40},
    key,
    config,
    address,
  )) {
    blocks.push(block);
  }
  for (const changed of [
    {part: 1},
    {parts: blocks.length + 1},
    {id: 'b'.repeat(32)},
    {cipher: '00'.repeat(16)},
    {recipient: 'eve'},
    {length: blocks[0].length + 16},
  ]) {
    await assert.rejects(
      verifyBlock({...blocks[0], ...changed}, key, config, address),
    );
  }
  await assert.rejects(openBlocks(blocks.slice(1), key, config, address));
  await assert.rejects(
    openBlocks([blocks[0], ...blocks.slice(0, -1)], key, config, address),
  );
  const other = [];
  for await (const block of sealBlocks(
    random(40),
    {type: 'file', name: 'x', mime: 'x', size: 40},
    key,
    config,
    address,
  )) {
    other.push(block);
  }
  const foreign = other[1];
  await assert.rejects(
    openBlocks([blocks[0], foreign, ...blocks.slice(2)], key, config, address),
  );
});
