import type {Bytes, CipherConfig, FileMetadata} from '#client/shared/types.js';
import test from 'node:test';
import assert from 'node:assert/strict';
import {parameters, modulus} from './dh-fixture.ts';
import {Twofish, Q} from '#client/crypto/twofish.js';
import {Magenta, EXP} from '#client/crypto/magenta.js';
import {hex, unhex, random, equal, utf8} from '#client/crypto/bytes.js';
import {MODES, PADDINGS, transform} from '#client/crypto/modes.js';
import {
  validateParameters,
  modPow,
  newKey,
  derive,
  validatePublic,
  fingerprint,
} from '#client/crypto/diffie-hellman.js';
import {sealBlocks, openBlocks} from '#client/crypto/message-blocks.js';
await test('Twofish: official known-answer vectors, 128/192/256-bit keys', () => {
  const vectors = [
    ['00'.repeat(16), '9f589f5cf6122c32b6bfec2f2ae8c35a'],
    ['00'.repeat(24), 'efa71f788965bd4453f860178fc19101'],
    ['00'.repeat(32), '57ff739d4dc92c1bd7fc01700cc8216f'],
    [
      '0123456789abcdeffedcba98765432100011223344556677',
      'cfd1d2e5a9be9cdf501f13b892bd2248',
    ],
    [
      '0123456789abcdeffedcba987654321000112233445566778899aabbccddeeff',
      '37527be0052334b89f0cfccae87cfa20',
    ],
  ];
  for (const [key, cipher] of vectors) {
    const c = new Twofish(unhex(key));
    assert.equal(hex(c.encryptBlock(new Uint8Array(16))), cipher);
    assert.equal(hex(c.decryptBlock(unhex(cipher))), '00'.repeat(16));
  }
  assert.equal(Q[0][0], 0xa9);
  assert.equal(Q[1][0], 0x75);
});
await test('MAGENTA: exponent permutation, key schedules and reciprocal structure', () => {
  assert.equal(new Set(EXP).size, 256);
  assert.deepEqual(
    [...EXP.slice(0, 10)],
    [1, 2, 4, 8, 16, 32, 64, 128, 101, 202],
  );
  assert.equal(EXP[255], 0);
  for (const n of [16, 24, 32]) {
    const key = Uint8Array.from({length: n}, (_, i) => i);
    const c = new Magenta(key);
    assert.ok(c.keys);
    assert.equal(c.keys.length, n === 32 ? 8 : 6);
    for (let i = 0; i < 30; i++) {
      const p = random(16);
      const enc = c.encryptBlock(p);
      assert.ok(equal(c.decryptBlock(enc), p));
      const swap = (b: Bytes) =>
        new Uint8Array([...b.slice(8), ...b.slice(0, 8)]);
      assert.ok(equal(swap(c.encryptBlock(swap(enc))), p));
    }
  }
});
await test(
  'Both ciphers: all modes, paddings, keys and boundary lengths ' +
    '(1,848 round trips)',
  () => {
    for (const algorithm of ['MAGENTA', 'Twofish'] as const) {
      for (const size of [16, 24, 32]) {
        for (const mode of MODES) {
          for (const padding of PADDINGS) {
            for (const length of [
              0, 1, 15, 16, 17, 32, 65, 97, 127, 128, 129,
            ]) {
              const p = random(length);
              if (length) {
                p[length - 1] = 0;
              }
              const key = random(size);
              const iv = random(16);
              const delta = random(16);
              delta[15] |= 1;
              const options = {algorithm, mode, padding, iv, delta, length};
              const enc = transform(p, key, options);
              assert.ok(equal(transform(enc, key, options, true), p));
            }
          }
        }
      }
    }
  },
);
await test('Input validation and key replacement', () => {
  for (const C of [Twofish, Magenta]) {
    assert.throws(() => new C(random(17)));
    const c = new C();
    assert.throws(() => c.encryptBlock(random(16)));
    c.setKey(random(16));
    assert.throws(() => c.encryptBlock(random(15)));
    const p = random(16);
    const before = c.encryptBlock(p);
    assert.throws(() => c.setKey(random(7)));
    assert.ok(equal(c.encryptBlock(p), before));
    c.setKey(random(32));
    assert.ok(!equal(c.encryptBlock(p), before));
  }
  assert.throws(() => unhex('x1'));
  assert.throws(() =>
    Reflect.apply(transform, undefined, [
      random(16),
      random(16),
      {algorithm: 'Twofish', mode: 'unknown', padding: 'PKCS7'},
    ]),
  );
});
await test('DH: RFC group14, subgroup rejection, shared key and context binding', async () => {
  assert.equal(modulus.toString(2).length, 2048);
  assert.equal(modPow(5n, 6n, 23n), 8n);
  assert.throws(() => modPow(2n, -1n, 7n));
  for (const n of [0n, 1n, modulus - 1n, modulus]) {
    assert.throws(() =>
      validatePublic(n.toString(16).padStart(512, '0'), parameters),
    );
  }
  const a = newKey(parameters);
  const b = newKey(parameters);
  const ka = await derive(a.privateKey, b.publicKey, 'room1', parameters);
  const kb = await derive(b.privateKey, a.publicKey, 'room1', parameters);
  assert.ok(equal(ka, kb));
  assert.ok(
    !equal(ka, await derive(a.privateKey, b.publicKey, 'room2', parameters)),
  );
  assert.equal(
    await fingerprint(a.publicKey, b.publicKey, 'room1'),
    await fingerprint(b.publicKey, a.publicKey, 'room1'),
  );
});
await test('Encrypt-then-MAC: metadata confidentiality and tamper rejection', async () => {
  const config: CipherConfig = {
    algorithm: 'MAGENTA',
    mode: 'CBC',
    padding: 'PKCS7',
  };
  const key = random(64);
  const data = utf8('Привет, мир!');
  const meta: FileMetadata = {
    type: 'text',
    name: 'secret.txt',
    mime: 'text/plain',
    size: data.length,
  };
  const address = {
    room: '1'.repeat(32),
    sender: 'alice',
    recipient: 'bobby',
    id: '2'.repeat(32),
    part: 0,
    parts: 1,
  };
  const blocks = [];
  for await (const block of sealBlocks(data, meta, key, config, address)) {
    blocks.push(block);
  }
  const e = blocks[0];
  assert.ok(!JSON.stringify(e).includes('secret.txt'));
  assert.ok(equal((await openBlocks(blocks, key, config, address)).data, data));
  for (const field of [
    'room',
    'sender',
    'id',
    'iv',
    'delta',
    'cipher',
    'tag',
  ] as const) {
    const changed = {
      ...e,
      [field]: (e[field][0] === '0' ? '1' : '0') + e[field].slice(1),
    };
    await assert.rejects(
      openBlocks([changed, ...blocks.slice(1)], key, config, address),
    );
  }
  await assert.rejects(
    openBlocks(
      [{...e, length: e.length + 1}, ...blocks.slice(1)],
      key,
      config,
      address,
    ),
  );
});
await test('MAGENTA: 9 NIST round-1 known-answer vectors (archived values)', () => {
  const vectors = [
    [
      'fffefdfcfbfaf9f8f7f6f5f4f3f2f1f0',
      '000102030405060708090a0b0c0d0e0f',
      '0909105491f0ef3d363eae828a504e2b',
    ],
    ['00'.repeat(16), '00'.repeat(16), 'ca7d2b729ff35fbd75e8c72e8049f7d4'],
    [
      '00'.repeat(16),
      '80' + '00'.repeat(15),
      'f6b50c496e9a97abe925da2e7c891974',
    ],
    [
      '80' + '00'.repeat(15),
      '00'.repeat(16),
      'd923ff2b95212ca5581693f71137aafa',
    ],
    [
      '40' + '00'.repeat(15),
      '00'.repeat(16),
      '462e3204fcee82beae4fa8cb66696502',
    ],
    ['00'.repeat(24), '00'.repeat(16), 'ca7d2b729ff35fbd75e8c72e8049f7d4'],
    [
      '80' + '00'.repeat(23),
      '00'.repeat(16),
      '588ebee01ddf366998f50d3ff58beaec',
    ],
    ['00'.repeat(32), '00'.repeat(16), 'f0f66c085c77ca9433c95e0300c71891'],
    [
      '80' + '00'.repeat(31),
      '00'.repeat(16),
      '9a199e39c2df1f1c17cea243f8e5147e',
    ],
  ];
  for (const [k, p, c] of vectors) {
    const cipher = new Magenta(unhex(k));
    assert.equal(hex(cipher.encryptBlock(unhex(p))), c);
    assert.equal(hex(cipher.decryptBlock(unhex(c))), p);
  }
});

await test('DH rejects malformed groups and accepts a different subgroup generator', async () => {
  for (const generatorHex of ['00', '01', parameters.modulusHex, 'invalid']) {
    assert.throws(() => validateParameters({...parameters, generatorHex}));
  }
  assert.throws(() =>
    validateParameters({...parameters, modulusHex: 'ff'.repeat(256)}),
  );
  assert.throws(() => validateParameters({...parameters, modulusHex: '17'}));
  const other = {...parameters, generatorHex: '04'};
  const a = newKey(other);
  const b = newKey(other);
  assert.ok(
    equal(
      await derive(a.privateKey, b.publicKey, 'room', other),
      await derive(b.privateKey, a.publicKey, 'room', other),
    ),
  );
});
