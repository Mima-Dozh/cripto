import {ValidationError} from '#client/shared/errors.js';
import type {Bytes, KeyPair, DhParameters} from '#client/shared/types.js';
import {random, hex, unhex, utf8} from '#client/crypto/bytes.js';
export function modPow(a: bigint, e: bigint, m: bigint): bigint {
  if (m <= 0n || e < 0n) {
    throw new ValidationError('Неверная степень');
  }
  let r = 1n % m;
  a = ((a % m) + m) % m;
  while (e) {
    if (e & 1n) {
      r = (r * a) % m;
    }
    a = (a * a) % m;
    e >>= 1n;
  }
  return r;
}
const checkedGroups = new Map<string, {p: bigint; q: bigint; g: bigint}>();
function probablePrime(n: bigint): boolean {
  for (const prime of [
    2n,
    3n,
    5n,
    7n,
    11n,
    13n,
    17n,
    19n,
    23n,
    29n,
    31n,
    37n,
  ]) {
    if (n % prime === 0n) {
      return n === prime;
    }
  }
  let d = n - 1n;
  let shifts = 0;
  while ((d & 1n) === 0n) {
    d >>= 1n;
    shifts++;
  }
  for (let round = 0; round < 64; round++) {
    let base: bigint;
    do {
      base = BigInt('0x' + hex(random(256)));
    } while (base < 2n || base > n - 2n);
    let x = modPow(base, d, n);
    if (x === 1n || x === n - 1n) {
      continue;
    }
    let passed = false;
    for (let step = 1; step < shifts; step++) {
      x = (x * x) % n;
      if (x === n - 1n) {
        passed = true;
        break;
      }
    }
    if (!passed) {
      return false;
    }
  }
  return true;
}
export function validateParameters(parameters: DhParameters) {
  if (
    !parameters ||
    !/^[0-9a-f]{512}$/i.test(parameters.modulusHex) ||
    !/^[0-9a-f]{1,512}$/i.test(parameters.generatorHex)
  ) {
    throw new ValidationError('Неверные параметры DH');
  }
  const id = parameters.modulusHex + ':' + parameters.generatorHex;
  const cached = checkedGroups.get(id);
  if (cached) {
    return cached;
  }
  const p = BigInt('0x' + parameters.modulusHex);
  const q = (p - 1n) / 2n;
  const g = BigInt('0x' + parameters.generatorHex);
  if (
    p.toString(2).length !== 2048 ||
    !(p & 1n) ||
    g < 2n ||
    g > p - 2n ||
    modPow(g, q, p) !== 1n ||
    !probablePrime(p) ||
    !probablePrime(q)
  ) {
    throw new ValidationError('Неверная группа DH');
  }
  const group = {p, q, g};
  if (checkedGroups.size >= 64) {
    checkedGroups.clear();
  }
  checkedGroups.set(id, group);
  return group;
}
export function validatePublic(
  value: string,
  parameters: DhParameters,
): bigint {
  if (typeof value !== 'string' || !/^[0-9a-f]{512}$/i.test(value)) {
    throw new ValidationError('Неверный публичный DH-ключ');
  }
  const {p, q} = validateParameters(parameters);
  const y = BigInt('0x' + value);
  if (y < 2n || y > p - 2n || modPow(y, q, p) !== 1n) {
    throw new ValidationError('DH-ключ не принадлежит подгруппе');
  }
  return y;
}
export function newKey(parameters: DhParameters): KeyPair {
  const {p, g} = validateParameters(parameters);
  let x;
  do {
    x = BigInt('0x' + hex(random(32)));
  } while (x < 2n);
  return {
    privateKey: x.toString(16),
    publicKey: modPow(g, x, p).toString(16).padStart(512, '0'),
  };
}
export async function derive(
  privateKey: string,
  peer: string,
  context: string,
  parameters: DhParameters,
): Promise<Bytes> {
  if (!/^[0-9a-f]{1,64}$/i.test(privateKey)) {
    throw new ValidationError('Неверный секрет DH');
  }
  const x = BigInt('0x' + privateKey);
  if (x < 2n) {
    throw new ValidationError('Секрет DH слишком мал');
  }
  const {p} = validateParameters(parameters);
  const y = validatePublic(peer, parameters);
  const shared = unhex(modPow(y, x, p).toString(16).padStart(512, '0'));
  const material = await crypto.subtle.importKey('raw', shared, 'HKDF', false, [
    'deriveBits',
  ]);
  const bits = await crypto.subtle.deriveBits(
    {
      name: 'HKDF',
      hash: 'SHA-256',
      salt: utf8('MAI-course26-v1'),
      info: utf8(context),
    },
    material,
    512,
  );
  shared.fill(0);
  return new Uint8Array(bits);
}
export async function fingerprint(
  a: string,
  b: string,
  context: string,
): Promise<string> {
  return hex(
    new Uint8Array(
      await crypto.subtle.digest(
        'SHA-256',
        utf8(context + '|' + [a, b].sort().join('|')),
      ),
    ),
  )
    .slice(0, 32)
    .match(/.{4}/g)!
    .join(' ');
}
