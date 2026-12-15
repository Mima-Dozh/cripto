import {cipher, validateTransformOptions} from '#client/crypto/modes.js';
import {xor} from '#client/crypto/bytes.js';
import {ValidationError} from '#client/shared/errors.js';
import type {Bytes, Mode, TransformOptions} from '#client/shared/types.js';

export function canParallelize(mode: Mode, decrypt = false): boolean {
  return (
    ['ECB', 'CTR', 'RandomDelta'].includes(mode) ||
    (decrypt && ['CBC', 'CFB'].includes(mode))
  );
}

function integer(bytes: Bytes): bigint {
  let value = 0n;
  for (const byte of bytes) {
    value = (value << 8n) | BigInt(byte);
  }
  return value;
}

// Each worker expands the key once. Jobs may arrive in any block order.
export function independentBlockTransform(
  key: Bytes,
  options: TransformOptions,
  decrypt = false,
): (index: number, block: Bytes, previous?: Bytes) => Bytes {
  validateTransformOptions(options);
  if (!canParallelize(options.mode, decrypt)) {
    throw new ValidationError('Режим требует последовательной обработки');
  }
  const algorithm = cipher(options.algorithm, key);
  const initialCounter = integer(options.iv);
  const step = options.mode === 'RandomDelta' ? integer(options.delta!) : 1n;
  return (index, block, previous) => {
    if (!Number.isSafeInteger(index) || index < 0 || block.length !== 16) {
      throw new ValidationError('Неверный номер или длина блока');
    }
    if (options.mode === 'ECB') {
      return decrypt
        ? algorithm.decryptBlock(block)
        : algorithm.encryptBlock(block);
    }
    if (options.mode === 'CBC' || options.mode === 'CFB') {
      const feedback = index === 0 ? options.iv : previous;
      if (!feedback || feedback.length !== 16) {
        throw new ValidationError('Нет предыдущего блока шифротекста');
      }
      return options.mode === 'CBC'
        ? xor(algorithm.decryptBlock(block), feedback)
        : xor(block, algorithm.encryptBlock(feedback));
    }
    // Taking the low 16 bytes implements addition modulo 2^128.
    let value = initialCounter + BigInt(index) * step;
    const counter = new Uint8Array(16);
    for (let position = 15; position >= 0; position--) {
      counter[position] = Number(value & 255n);
      value >>= 8n;
    }
    if (options.mode === 'CTR') {
      return xor(block, algorithm.encryptBlock(counter));
    }
    return decrypt
      ? xor(algorithm.decryptBlock(block), counter)
      : algorithm.encryptBlock(xor(block, counter));
  };
}
