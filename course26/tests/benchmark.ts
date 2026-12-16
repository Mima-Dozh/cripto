import type {TransformOptions} from '#client/shared/types.js';
import {performance} from 'node:perf_hooks';
import {transform} from '#client/crypto/modes.js';
import {random, equal} from '#client/crypto/bytes.js';
for (const algorithm of ['Twofish', 'MAGENTA'] as const) {
  const data = random(65536),
    key = random(32),
    options: TransformOptions = {
      algorithm,
      mode: 'CTR',
      padding: 'PKCS7',
      iv: random(16),
      length: data.length,
    };
  const start = performance.now(),
    encrypted = transform(data, key, options),
    middle = performance.now(),
    restored = transform(encrypted, key, options, true),
    end = performance.now();
  if (!equal(data, restored)) throw Error('Mismatch');
  console.log(
    '' +
      `${algorithm}` +
      ': 65536 bytes, encrypt ' +
      `${(middle - start).toFixed(2)}` +
      ' ms, decrypt ' +
      `${(end - middle).toFixed(2)}` +
      ' ms, OK',
  );
}
