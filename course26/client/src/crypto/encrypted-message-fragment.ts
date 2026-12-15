import {IntegrityError} from '#client/shared/errors.js';
import type {
  Bytes,
  EncryptedMessageFragment,
  CipherConfig,
  Progress,
  Opened,
} from '#client/shared/types.js';
import {text, unhex} from '#client/crypto/bytes.js';
import {transform} from '#client/crypto/modes.js';
export const canonical = (e: Omit<EncryptedMessageFragment, 'tag'>) =>
  JSON.stringify([
    e.v,
    e.room,
    e.sender,
    e.id,
    e.part,
    e.parts,
    e.iv,
    e.delta,
    e.length,
    e.cipher,
  ]);
export async function macKey(key: Bytes) {
  return crypto.subtle.importKey(
    'raw',
    key.slice(32),
    {name: 'HMAC', hash: 'SHA-256'},
    false,
    ['sign', 'verify'],
  );
}
export function decryptMessage(
  e: EncryptedMessageFragment,
  key: Bytes,
  config: CipherConfig,
  onProgress?: Progress,
): Opened {
  const plain = transform(
    unhex(e.cipher),
    key.slice(0, 32),
    {...config, iv: unhex(e.iv), delta: unhex(e.delta), length: e.length},
    true,
    onProgress,
  );
  return decodeMessage(plain);
}

export function decodeMessage(plain: Bytes): Opened {
  if (plain.length < 4) {
    throw new IntegrityError('Нет метаданных');
  }
  const n = new DataView(plain.buffer, plain.byteOffset).getUint32(0);
  if (n > 4096 || 4 + n > plain.length) {
    throw new IntegrityError('Неверные метаданные');
  }
  const meta = JSON.parse(text(plain.subarray(4, 4 + n)));
  if (
    typeof meta.name !== 'string' ||
    typeof meta.mime !== 'string' ||
    !['text', 'file'].includes(meta.type) ||
    !Number.isSafeInteger(meta.size) ||
    meta.size < 0 ||
    meta.size > 16 * 1024 * 1024
  ) {
    throw new IntegrityError('Неверное описание файла');
  }
  return {meta, data: plain.slice(4 + n)};
}
