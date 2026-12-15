import {CryptoError} from '#client/shared/errors.js';
import {runFeistel} from '#client/crypto/feistel.js';
import type {Bytes} from '#client/shared/types.js';
import {
  SymmetricCipher,
  checkKey,
  checkBlock,
  multiplyInGaloisField,
  concat,
  xor,
} from '#client/crypto/bytes.js';

const FIELD_POLYNOMIAL = (1 << 8) | (1 << 6) | (1 << 5) | (1 << 2) | 1;

const SUBKEY_ORDER_BY_KEY_LENGTH: Readonly<Record<number, readonly number[]>> =
  {
    16: [0, 0, 1, 1, 0, 0],
    24: [0, 1, 2, 2, 1, 0],
    32: [0, 1, 2, 3, 3, 2, 1, 0],
  };

export const EXP = new Uint8Array(256);
let power = 1;
for (let i = 0; i < 255; i++) {
  EXP[i] = power;
  power = multiplyInGaloisField(power, 2, FIELD_POLYNOMIAL);
}
EXP[255] = 0;
export function pi(x: Bytes): Bytes {
  const out = new Uint8Array(16);
  for (let i = 0; i < 8; i++) {
    out[2 * i] = EXP[x[i] ^ EXP[x[i + 8]]];
    out[2 * i + 1] = EXP[x[i + 8] ^ EXP[x[i]]];
  }
  return out;
}
export function magentaT(x: Bytes): Bytes {
  for (let i = 0; i < 4; i++) {
    x = pi(x);
  }
  return x;
}
export function magentaS(x: Bytes): Bytes {
  const result = new Uint8Array(16);

  for (let i = 0; i < 8; i++) {
    result[i] = x[2 * i];
  }

  for (let i = 0; i < 8; i++) {
    result[8 + i] = x[2 * i + 1];
  }

  return result;
}
export function magentaF(right: Bytes, key: Bytes): Bytes {
  const input = concat(right, key);
  let c = magentaT(input);
  for (let i = 1; i < 3; i++) {
    c = magentaT(xor(input, magentaS(c)));
  }
  return magentaS(c).slice(0, 8);
}
export class Magenta extends SymmetricCipher {
  keys?: Bytes[];
  constructor(key?: Bytes) {
    super();
    if (key) {
      this.setKey(key);
    }
  }
  setKey(key: Bytes) {
    checkKey(key);
    const order = SUBKEY_ORDER_BY_KEY_LENGTH[key.length];
    this.keys = order.map(i => key.slice(8 * i, 8 * i + 8));
  }
  encryptBlock(block: Bytes): Bytes {
    return this.transformBlock(block, false);
  }
  decryptBlock(block: Bytes): Bytes {
    return this.transformBlock(block, true);
  }
  private transformBlock(block: Bytes, decrypt: boolean): Bytes {
    checkBlock(block);
    const keys = this.keys;
    if (!keys) {
      throw new CryptoError('Ключ не задан');
    }
    const [left, right] = runFeistel(
      block.slice(0, 8),
      block.slice(8),
      {
        rounds: keys.length,
        roundFunction: (half, round) => magentaF(half, keys[round]),
        combine: xor,
      },
      decrypt,
    );
    return concat(left, right);
  }
}
