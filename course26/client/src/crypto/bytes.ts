import {ValidationError} from '#client/shared/errors.js';
import type {Bytes} from '#client/shared/types.js';
export const utf8 = (s: string): Bytes => new TextEncoder().encode(s);
export const text = (b: Bytes) =>
  new TextDecoder('utf-8', {fatal: true}).decode(b);
export const hex = (b: Uint8Array) =>
  Array.from(b, x => x.toString(16).padStart(2, '0')).join('');
export function unhex(s: string): Bytes {
  if (typeof s !== 'string' || !/^(?:[0-9a-f]{2})*$/i.test(s)) {
    throw new ValidationError('Неверная hex-строка');
  }
  return Uint8Array.from(s.match(/../g) || [], x => parseInt(x, 16));
}
export function concat(...bs: Bytes[]): Bytes {
  const r = new Uint8Array(bs.reduce((s, b) => s + b.length, 0));
  let n = 0;
  for (const b of bs) {
    r.set(b, n);
    n += b.length;
  }
  return r;
}
export function xor(a: Bytes, b: Bytes): Bytes {
  if (a.length !== b.length) {
    throw new ValidationError('Размеры XOR');
  }
  return a.map((x, i) => x ^ b[i]);
}
export function random(n: number): Bytes {
  const a = new Uint8Array(n);
  for (let i = 0; i < n; i += 65536) {
    crypto.getRandomValues(a.subarray(i, i + 65536));
  }
  return a;
}
export const equal = (a: Bytes, b: Bytes) =>
  a.length === b.length && a.every((v, i) => v === b[i]);
export const rol = (x: number, n: number) =>
  ((x << n) | (x >>> (32 - n))) >>> 0;
export const ror = (x: number, n: number) =>
  ((x >>> n) | (x << (32 - n))) >>> 0;
export const word = (b: Bytes, i = 0) =>
  (b[i] | (b[i + 1] << 8) | (b[i + 2] << 16) | (b[i + 3] << 24)) >>> 0;
export function words(a: number[]): Bytes {
  const b = new Uint8Array(a.length * 4);
  a.forEach((v, i) => {
    for (let j = 0; j < 4; j++) {
      b[4 * i + j] = v >>> (j * 8);
    }
  });
  return b;
}
export function checkKey(k: Bytes) {
  if (!(k instanceof Uint8Array) || ![16, 24, 32].includes(k.length)) {
    throw new ValidationError('Ключ должен содержать 16, 24 или 32 байта');
  }
}
export function checkBlock(b: Bytes) {
  if (!(b instanceof Uint8Array) || b.length !== 16) {
    throw new ValidationError('Блок должен содержать 16 байтов');
  }
}

export function multiplyInGaloisField(a: number, b: number, p: number) {
  let r = 0;
  for (let i = 0; i < 8; i++) {
    if (b & 1) {
      r ^= a;
    }
    a <<= 1;
    if (a & 256) {
      a ^= p;
    }
    b >>>= 1;
  }
  return r & 255;
}
export abstract class SymmetricCipher {
  get blockSize() {
    return 16;
  }
  abstract setKey(key: Bytes): void;
  abstract encryptBlock(block: Bytes): Bytes;
  abstract decryptBlock(block: Bytes): Bytes;
}
