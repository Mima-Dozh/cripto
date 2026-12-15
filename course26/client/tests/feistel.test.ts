import assert from 'node:assert/strict';
import test from 'node:test';
import {runFeistel} from '#client/crypto/feistel.js';
import type {FeistelOptions} from '#client/crypto/feistel.js';

await test('Feistel: known rounds, half order and reverse key order', () => {
  const visited: number[] = [];
  const keys = [3, 5, 7];
  const options: FeistelOptions<number> = {
    rounds: keys.length,
    roundFunction: (half, round) => {
      visited.push(round);
      return half + keys[round];
    },
    combine: (half, output) => half ^ output,
  };
  assert.deepEqual(runFeistel(1, 2, {...options, rounds: 1}), [2, 4]);
  assert.deepEqual(runFeistel(1, 2, {...options, rounds: 2}), [4, 11]);
  visited.length = 0;
  const encrypted = runFeistel(1, 2, options);
  assert.deepEqual(encrypted, [11, 22]);
  assert.deepEqual(visited, [0, 1, 2]);
  visited.length = 0;
  assert.deepEqual(runFeistel(...encrypted, options, true), [1, 2]);
  assert.deepEqual(visited, [2, 1, 0]);
});

await test('Feistel: explicitly invert a non-self-inverse combination', () => {
  const options: FeistelOptions<number> = {
    rounds: 2,
    roundFunction: (half, round) => (3 * half + round) & 255,
    combine: (half, output) => (half + output) & 255,
    invertCombine: (half, output) => (half - output) & 255,
  };
  assert.deepEqual(runFeistel(10, 20, options), [70, 231]);
  assert.deepEqual(runFeistel(70, 231, options, true), [10, 20]);
});

await test('Feistel: zero rounds are identity; invalid round counts are rejected', () => {
  const options: FeistelOptions<number> = {
    rounds: 0,
    roundFunction: () => {
      throw new Error('A zero-round network must not evaluate F');
    },
    combine: (half, output) => half ^ output,
  };
  assert.deepEqual(runFeistel(17, 29, options), [17, 29]);
  assert.deepEqual(runFeistel(17, 29, options, true), [17, 29]);
  for (const rounds of [-1, 0.5, NaN, Infinity]) {
    assert.throws(() => runFeistel(17, 29, {...options, rounds}), RangeError);
  }
});
