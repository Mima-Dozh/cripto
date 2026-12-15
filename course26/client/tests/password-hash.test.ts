import test from 'node:test';
import assert from 'node:assert/strict';
import {scryptSync} from 'node:crypto';
import {passwordHash, newPasswordSalt} from '#client/auth/password-hash.js';
import {encode, decode} from '#client/rpc/rpc.js';

await test('Browser scrypt matches existing server hashes, including UTF-8 passwords', async () => {
  const salt = '00112233445566778899aabbccddeeff';
  for (const password of ['Password-test-26', 'Секретный пароль 26 🔑']) {
    assert.equal(
      await passwordHash(password, salt),
      scryptSync(password, salt, 64, {N: 16384, r: 8, p: 1}).toString('hex'),
    );
  }
  const otherSalt = newPasswordSalt();
  assert.match(otherSalt, /^[a-f0-9]{32}$/);
  assert.notEqual(newPasswordSalt(), otherSalt);
  assert.notEqual(
    await passwordHash('Password-test-26', salt),
    await passwordHash('Password-test-26', otherSalt),
  );
});

await test('Authentication messages carry hash and salt, never a password field', async () => {
  const salt = newPasswordSalt();
  const hash = await passwordHash('Password-test-26', salt);
  const register = {login: 'alice', hash, salt};
  assert.deepEqual(
    decode(
      'RegisterRequest',
      encode('RegisterRequest', {
        ...register,
        password: 'must-not-be-sent',
      }),
    ),
    register,
  );
  assert.deepEqual(
    decode(
      'LoginRequest',
      encode('LoginRequest', {
        login: 'alice',
        hash,
        password: 'must-not-be-sent',
        salt,
      }),
    ),
    {login: 'alice', hash},
  );
  assert.deepEqual(
    decode('SaltRequest', encode('SaltRequest', {login: 'alice'})),
    {login: 'alice'},
  );
});

await test('Password and salt validation rejects invalid client input', async () => {
  await assert.rejects(passwordHash('short', newPasswordSalt()), /Пароль/);
  await assert.rejects(
    passwordHash('я'.repeat(65), newPasswordSalt()),
    /Пароль/,
  );
  await assert.rejects(passwordHash('Password-test-26', 'bad-salt'), /соль/);
});
