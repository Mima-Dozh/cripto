import {CryptoError} from '#client/shared/errors.js';
import {runFeistel} from '#client/crypto/feistel.js';
import type {FeistelOptions} from '#client/crypto/feistel.js';
import type {Bytes} from '#client/shared/types.js';
import {
  SymmetricCipher,
  checkKey,
  checkBlock,
  multiplyInGaloisField,
  rol,
  ror,
  word,
  words,
} from '#client/crypto/bytes.js';

const nibble = [
  [
    '817d6f320b59eca4',
    'ecb81235f4a6709d',
    'ba5e6d90c8f32471',
    'd7f4126e9b3085ca',
  ],
  [
    '28bdf76e31940ac5',
    '1e2b4c376da5f908',
    '4c75169a0ed82b3f',
    'b951c3de647f208a',
  ],
].map(t => t.map(s => Array.from(s, c => parseInt(c, 16))));
function perm(x: number, t: number[][]) {
  let a = x >>> 4;
  let b = x & 15;
  let c = a ^ b;
  let d = a ^ ((b >>> 1) | ((b & 1) << 3)) ^ ((a << 3) & 15);
  a = t[0][c];
  b = t[1][d];
  c = a ^ b;
  d = a ^ ((b >>> 1) | ((b & 1) << 3)) ^ ((a << 3) & 15);
  return t[2][c] | (t[3][d] << 4);
}
export const Q = nibble.map(t =>
  Uint8Array.from({length: 256}, (_, x) => perm(x, t)),
);
const MDS = [
  [0x01, 0xef, 0x5b, 0x5b],
  [0x5b, 0xef, 0xef, 0x01],
  [0xef, 0x5b, 0x01, 0xef],
  [0xef, 0x01, 0xef, 0x5b],
];
const RS = [
  [0x01, 0xa4, 0x55, 0x87, 0x5a, 0x58, 0xdb, 0x9e],
  [0xa4, 0x56, 0x82, 0xf3, 0x1e, 0xc6, 0x68, 0xe5],
  [0x02, 0xa1, 0xfc, 0xc1, 0x47, 0xae, 0x3d, 0x19],
  [0xa4, 0x55, 0x87, 0x5a, 0x58, 0xdb, 0x9e, 0x03],
];
const byte = (w: number, j: number) => (w >>> (8 * j)) & 255;
function sub(x: number, j: number, L: number[]) {
  if (L.length === 4) {
    x = Q[[1, 0, 0, 1][j]][x] ^ byte(L[3], j);
  }
  if (L.length >= 3) {
    x = Q[[1, 1, 0, 0][j]][x] ^ byte(L[2], j);
  }
  x = Q[[0, 1, 0, 1][j]][x] ^ byte(L[1], j);
  x = Q[[0, 0, 1, 1][j]][x] ^ byte(L[0], j);
  return Q[[1, 0, 1, 0][j]][x];
}
function column(x: number, j: number) {
  let r = 0;
  for (let i = 0; i < 4; i++) {
    r ^= multiplyInGaloisField(MDS[i][j], x, 0x169) << (8 * i);
  }
  return r >>> 0;
}
function h(x: number, L: number[]) {
  let r = 0;
  for (let j = 0; j < 4; j++) {
    r ^= column(sub(byte(x, j), j, L), j);
  }
  return r >>> 0;
}
type WordPair = readonly [number, number];

export class Twofish extends SymmetricCipher {
  private readonly feistelOptions: FeistelOptions<WordPair> = {
    rounds: 16,
    roundFunction: ([a, b], round) => this.f(a, b, round),
    combine: ([a, b], [u, v]) => [ror(a ^ u, 1), rol(b, 1) ^ v],
    invertCombine: ([a, b], [u, v]) => [rol(a, 1) ^ u, ror(b ^ v, 1)],
  };
  keys!: Uint32Array;
  tables!: Uint32Array[];
  constructor(key?: Bytes) {
    super();
    if (key) {
      this.setKey(key);
    }
  }
  setKey(key: Bytes) {
    checkKey(key);
    const k = key.length / 8;
    const even: number[] = [];
    const odd: number[] = [];
    const S: number[] = [];
    for (let i = 0; i < k; i++) {
      even.push(word(key, 8 * i));
      odd.push(word(key, 8 * i + 4));
      let w = 0;
      for (let r = 0; r < 4; r++) {
        let z = 0;
        for (let j = 0; j < 8; j++) {
          z ^= multiplyInGaloisField(RS[r][j], key[8 * i + j], 0x14d);
        }
        w ^= z << (8 * r);
      }
      S.unshift(w >>> 0);
    }
    this.keys = new Uint32Array(40);
    for (let i = 0; i < 20; i++) {
      const a = h(2 * i * 0x01010101, even);
      const b = rol(h((2 * i + 1) * 0x01010101, odd), 8);
      this.keys[2 * i] = (a + b) >>> 0;
      this.keys[2 * i + 1] = rol((a + 2 * b) >>> 0, 9);
    }
    this.tables = Array.from({length: 4}, (_, j) =>
      Uint32Array.from({length: 256}, (_, x) => column(sub(x, j, S), j)),
    );
  }
  g(x: number) {
    return (
      (this.tables[0][x & 255] ^
        this.tables[1][(x >>> 8) & 255] ^
        this.tables[2][(x >>> 16) & 255] ^
        this.tables[3][x >>> 24]) >>>
      0
    );
  }
  f(a: number, b: number, r: number): WordPair {
    const x = this.g(a);
    const y = this.g(rol(b, 8));
    return [
      (x + y + this.keys[8 + 2 * r]) >>> 0,
      (x + 2 * y + this.keys[9 + 2 * r]) >>> 0,
    ];
  }
  encryptBlock(block: Bytes): Bytes {
    checkBlock(block);
    if (!this.keys) {
      throw new CryptoError('Ключ не задан');
    }
    const input = [0, 1, 2, 3].map(i => word(block, i * 4) ^ this.keys[i]);
    // Twofish applies F to the first word pair, so it is the network's right half.
    const [[c, d], [a, b]] = runFeistel<WordPair>(
      [input[2], input[3]],
      [input[0], input[1]],
      this.feistelOptions,
    );
    return words([
      c ^ this.keys[4],
      d ^ this.keys[5],
      a ^ this.keys[6],
      b ^ this.keys[7],
    ]);
  }
  decryptBlock(block: Bytes): Bytes {
    checkBlock(block);
    if (!this.keys) {
      throw new CryptoError('Ключ не задан');
    }
    const input = [0, 1, 2, 3].map(i => word(block, i * 4) ^ this.keys[4 + i]);
    // Ciphertext already includes the final half swap and output whitening.
    const [[c, d], [a, b]] = runFeistel<WordPair>(
      [input[0], input[1]],
      [input[2], input[3]],
      this.feistelOptions,
      true,
    );
    return words([
      a ^ this.keys[0],
      b ^ this.keys[1],
      c ^ this.keys[2],
      d ^ this.keys[3],
    ]);
  }
}
