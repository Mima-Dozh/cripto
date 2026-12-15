import {ValidationError} from '#client/shared/errors.js';
import type {
  Bytes,
  Algorithm,
  Mode,
  Padding,
  TransformOptions,
  Progress,
} from '#client/shared/types.js';
import {concat, xor, random} from '#client/crypto/bytes.js';
import {Twofish} from '#client/crypto/twofish.js';
import {Magenta} from '#client/crypto/magenta.js';
export const MODES: readonly Mode[] = [
  'ECB',
  'CBC',
  'PCBC',
  'CFB',
  'OFB',
  'CTR',
  'RandomDelta',
];
export const PADDINGS: readonly Padding[] = [
  'Zeros',
  'ANSI_X923',
  'PKCS7',
  'ISO10126',
];
export function cipher(name: Algorithm, key: Bytes) {
  if (name === 'Twofish') {
    return new Twofish(key);
  }
  if (name === 'MAGENTA') {
    return new Magenta(key);
  }
  throw new ValidationError('Неизвестный алгоритм');
}
export function pad(data: Bytes, kind: Padding): Bytes {
  if (!PADDINGS.includes(kind)) {
    throw new ValidationError('Неизвестная набивка');
  }
  let n = 16 - (data.length % 16);
  if (kind === 'Zeros' && n === 16) {
    n = 0;
  }
  const tail = new Uint8Array(n);
  if (kind === 'PKCS7') {
    tail.fill(n);
  }
  if (kind === 'ISO10126' && n) {
    tail.set(random(n - 1));
  }
  if (n && kind !== 'Zeros') {
    tail[n - 1] = n;
  }
  return concat(data, tail);
}
export function unpad(data: Bytes, kind: Padding, length: number): Bytes {
  if (
    data.length % 16 ||
    !Number.isSafeInteger(length) ||
    length < 0 ||
    length > data.length
  ) {
    throw new ValidationError('Неверная длина');
  }
  const n = data.length - length;
  if (kind === 'Zeros') {
    if (n > 15 || data.subarray(length).some(x => x !== 0)) {
      throw new ValidationError('Неверная Zeros');
    }
  } else {
    if (n < 1 || n > 16 || data.at(-1) !== n) {
      throw new ValidationError('Неверная набивка');
    }
    if (kind === 'PKCS7' && data.subarray(length).some(x => x !== n)) {
      throw new ValidationError('Неверная PKCS7');
    }
    if (kind === 'ANSI_X923' && data.subarray(length, -1).some(x => x !== 0)) {
      throw new ValidationError('Неверная X923');
    }
  }
  return data.slice(0, length);
}
function add(a: Bytes, b: Bytes): Bytes {
  const r = a.slice();
  let c = 0;
  for (let i = 15; i >= 0; i--) {
    c += a[i] + b[i];
    r[i] = c;
    c >>>= 8;
  }
  return r;
}
export function validateTransformOptions(options: TransformOptions): void {
  const {mode, padding, iv, delta} = options;
  if (!MODES.includes(mode) || !PADDINGS.includes(padding)) {
    throw new ValidationError('Неверные настройки');
  }
  if (!(iv instanceof Uint8Array) || iv.length !== 16) {
    throw new ValidationError('IV должен содержать 16 байтов');
  }
  if (
    mode === 'RandomDelta' &&
    (!(delta instanceof Uint8Array) || delta.length !== 16 || !(delta[15] & 1))
  ) {
    throw new ValidationError(
      'Delta должна быть нечётной и содержать 16 байтов',
    );
  }
}
// A separate state belongs to each message; feedback/counter survive between calls.
export function blockTransform(
  key: Bytes,
  options: TransformOptions,
  decrypt = false,
): (block: Bytes) => Bytes {
  validateTransformOptions(options);
  const {algorithm, mode, iv, delta} = options;
  const c = cipher(algorithm, key);
  let feedback = iv.slice();
  let counter = iv.slice();
  const one = new Uint8Array(16);
  one[15] = 1;
  return (b: Bytes) => {
    if (b.length !== 16) {
      throw new ValidationError('Неполный блок');
    }
    let result;
    switch (mode) {
      case 'ECB':
        result = decrypt ? c.decryptBlock(b) : c.encryptBlock(b);
        break;
      case 'CBC':
        if (decrypt) {
          result = xor(c.decryptBlock(b), feedback);
          feedback = b.slice();
        } else {
          result = c.encryptBlock(xor(b, feedback));
          feedback = result;
        }
        break;
      case 'PCBC':
        result = decrypt
          ? xor(c.decryptBlock(b), feedback)
          : c.encryptBlock(xor(b, feedback));
        feedback = xor(b, result);
        break;
      case 'CFB':
        result = xor(b, c.encryptBlock(feedback));
        feedback = decrypt ? b.slice() : result;
        break;
      case 'OFB':
        feedback = c.encryptBlock(feedback);
        result = xor(b, feedback);
        break;
      case 'CTR':
        result = xor(b, c.encryptBlock(counter));
        counter = add(counter, one);
        break;
      case 'RandomDelta':
        result = decrypt
          ? xor(c.decryptBlock(b), counter)
          : c.encryptBlock(xor(b, counter));
        counter = add(counter, delta!);
        break;
    }
    return result;
  };
}

export function transform(
  data: Bytes,
  key: Bytes,
  options: TransformOptions,
  decrypt = false,
  onProgress: Progress = () => {},
): Bytes {
  const nextBlock = blockTransform(key, options, decrypt);
  const input = decrypt ? data : pad(data, options.padding);
  if (input.length % 16) {
    throw new ValidationError('Неполный блок');
  }
  const output = new Uint8Array(input.length);
  for (let pos = 0; pos < input.length; pos += 16) {
    output.set(nextBlock(input.subarray(pos, pos + 16)), pos);
    if (pos % 4096 === 0) {
      onProgress((pos + 16) / Math.max(16, input.length));
    }
  }
  onProgress(1);
  return decrypt
    ? unpad(output, options.padding, options.length ?? -1)
    : output;
}
