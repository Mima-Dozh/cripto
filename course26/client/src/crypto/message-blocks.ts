import {orderedBlocks} from '#client/crypto/block-execution.js';
import type {BlockExecution} from '#client/crypto/block-execution.js';
import {blockTransform, pad, unpad} from '#client/crypto/modes.js';
import {
  canonical,
  macKey,
  decodeMessage,
} from '#client/crypto/encrypted-message-fragment.js';
import {hex, unhex, utf8, random, concat} from '#client/crypto/bytes.js';
import {IntegrityError} from '#client/shared/errors.js';
import type {
  Address,
  Bytes,
  CipherConfig,
  EncryptedMessageFragment,
  Opened,
  Progress,
  FileMetadata,
} from '#client/shared/types.js';

export const BLOCK_BYTES = 16;
export const MAX_ENVELOPE_BYTES = 16 * 1024 * 1024 + 4096 + 4;
export const MAX_MESSAGE_BLOCKS = Math.ceil(MAX_ENVELOPE_BYTES / BLOCK_BYTES);

// A bounded window encrypts ahead; awaiting the consumer preserves backpressure.
export async function* sealBlocks(
  data: Bytes,
  meta: FileMetadata,
  key: Bytes,
  config: CipherConfig,
  address: Address,
  progress?: Progress,
  execution?: BlockExecution,
): AsyncGenerator<EncryptedMessageFragment, {parts: number}, void> {
  execution?.signal?.throwIfAborted();
  const metadata = utf8(JSON.stringify(meta));
  if (
    metadata.length > 4096 ||
    data.length !== meta.size ||
    data.length > 16 * 1024 * 1024 ||
    !address.recipient
  ) {
    throw new IntegrityError('Неверные параметры сообщения');
  }
  const size = new Uint8Array(4);
  new DataView(size.buffer).setUint32(0, metadata.length);
  const prefix = concat(size, metadata);
  const length = prefix.length + data.length;
  const remainder = length % BLOCK_BYTES;
  const tail = pad(new Uint8Array(remainder), config.padding).slice(remainder);
  const parts = (length + tail.length) / BLOCK_BYTES;
  const iv = random(BLOCK_BYTES);
  const delta =
    config.mode === 'RandomDelta'
      ? random(BLOCK_BYTES)
      : new Uint8Array(BLOCK_BYTES);
  if (config.mode === 'RandomDelta') {
    delta[15] |= 1;
  }
  const signingKey = await macKey(key);
  execution?.signal?.throwIfAborted();
  const options = {...config, iv, delta};
  const executor = execution?.create(key.slice(0, 32), options, false);
  try {
    const encrypt = executor
      ? undefined
      : blockTransform(key.slice(0, 32), options);
    const segments = [prefix, data, tail];
    const encryptPart = async (part: number): Promise<Bytes> => {
      const plainBlock = new Uint8Array(BLOCK_BYTES);
      const offset = part * BLOCK_BYTES;
      let segmentStart = 0;
      for (const segment of segments) {
        const from = Math.max(offset, segmentStart);
        const to = Math.min(
          offset + BLOCK_BYTES,
          segmentStart + segment.length,
        );
        if (from < to) {
          plainBlock.set(
            segment.subarray(from - segmentStart, to - segmentStart),
            from - offset,
          );
        }
        segmentStart += segment.length;
      }
      return executor
        ? executor.transform(part, plainBlock)
        : encrypt!(plainBlock);
    };
    let part = 0;
    for await (const encrypted of orderedBlocks(
      parts,
      executor?.size ?? 1,
      encryptPart,
      execution?.signal,
    )) {
      const block: EncryptedMessageFragment = {
        ...address,
        v: 3,
        part,
        parts,
        iv: hex(iv),
        delta: hex(delta),
        length,
        cipher: hex(encrypted),
        tag: '',
      };
      block.tag = hex(
        new Uint8Array(
          await crypto.subtle.sign(
            'HMAC',
            signingKey,
            utf8(canonicalBlock(block)),
          ),
        ),
      );
      execution?.signal?.throwIfAborted();
      progress?.((part + 1) / parts);
      yield block;
      part++;
    }
    return {parts};
  } finally {
    executor?.dispose();
  }
}

// Bind the recipient as well as the block number and total count.
function canonicalBlock(block: EncryptedMessageFragment): string {
  return JSON.stringify([canonical(block), block.recipient]);
}

export async function verifyBlock(
  block: EncryptedMessageFragment,
  key: Bytes,
  config: CipherConfig,
  expected: Pick<Address, 'room' | 'sender' | 'recipient'>,
): Promise<void> {
  const parts =
    config.padding === 'Zeros'
      ? Math.ceil(block.length / BLOCK_BYTES)
      : Math.floor(block.length / BLOCK_BYTES) + 1;
  if (
    block.v !== 3 ||
    !block.recipient ||
    block.recipient !== expected.recipient ||
    block.room !== expected.room ||
    block.sender !== expected.sender ||
    !Number.isSafeInteger(block.length) ||
    block.length < 4 ||
    block.length > MAX_ENVELOPE_BYTES ||
    !Number.isInteger(block.parts) ||
    block.parts !== parts ||
    block.parts > MAX_MESSAGE_BLOCKS ||
    !Number.isInteger(block.part) ||
    block.part < 0 ||
    block.part >= block.parts ||
    !/^[a-f0-9]{32}$/.test(block.cipher) ||
    !/^[a-f0-9]{32}$/.test(block.iv) ||
    !/^[a-f0-9]{32}$/.test(block.delta) ||
    !/^[a-f0-9]{64}$/.test(block.tag)
  ) {
    throw new IntegrityError('Неверный криптографический блок');
  }
  if (
    !(await crypto.subtle.verify(
      'HMAC',
      await macKey(key),
      unhex(block.tag),
      utf8(canonicalBlock(block)),
    ))
  ) {
    throw new IntegrityError('Нарушена целостность блока');
  }
}

export async function openBlocks(
  blocks: EncryptedMessageFragment[],
  key: Bytes,
  config: CipherConfig,
  expected: Pick<Address, 'room' | 'sender' | 'recipient'>,
  progress?: Progress,
  execution?: BlockExecution,
): Promise<Opened> {
  execution?.signal?.throwIfAborted();
  const first = blocks[0];
  if (!first || blocks.length !== first.parts) {
    throw new IntegrityError('Не все блоки сообщения получены');
  }
  const ordered = [...blocks].sort((a, b) => a.part - b.part);
  for (const [part, block] of ordered.entries()) {
    if (
      block.part !== part ||
      block.id !== first.id ||
      block.parts !== first.parts ||
      block.iv !== first.iv ||
      block.delta !== first.delta ||
      block.length !== first.length
    ) {
      throw new IntegrityError('Несогласованные блоки сообщения');
    }
    await verifyBlock(block, key, config, expected);
    execution?.signal?.throwIfAborted();
  }
  const options = {
    ...config,
    iv: unhex(first.iv),
    delta: unhex(first.delta),
    length: first.length,
  };
  const executor = execution?.create(key.slice(0, 32), options, true);
  let result: Opened;
  try {
    const decrypt = executor
      ? undefined
      : blockTransform(key.slice(0, 32), options, true);
    const plain = new Uint8Array(ordered.length * BLOCK_BYTES);
    let part = 0;
    for await (const block of orderedBlocks(
      ordered.length,
      executor?.size ?? 1,
      async index => {
        const cipher = unhex(ordered[index].cipher);
        return executor
          ? executor.transform(
              index,
              cipher,
              index > 0 ? unhex(ordered[index - 1].cipher) : undefined,
            )
          : decrypt!(cipher);
      },
      execution?.signal,
    )) {
      plain.set(block, part * BLOCK_BYTES);
      part++;
      if (executor || part % 256 === 1 || part === ordered.length) {
        progress?.(part / ordered.length);
      }
    }
    result = decodeMessage(unpad(plain, config.padding, first.length));
  } finally {
    executor?.dispose();
  }
  if (result.data.length !== result.meta.size) {
    throw new IntegrityError('Длина сообщения не совпадает');
  }
  return result;
}
