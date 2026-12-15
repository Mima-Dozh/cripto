import {hex, random, utf8} from '#client/crypto/bytes.js';
import {ValidationError} from '#client/shared/errors.js';

export function newPasswordSalt() {
  return hex(random(16));
}

export async function passwordHash(password: string, salt: string) {
  const bytes = utf8(password);
  if (bytes.length < 8 || bytes.length > 128) {
    throw new ValidationError('Пароль: от 8 до 128 байт');
  }
  if (!/^[a-f0-9]{32}$/.test(salt)) {
    throw new ValidationError('Неверная соль пароля');
  }
  // build.ts copies the dependency here; the URL also works under the browser CSP.
  const moduleUrl = '#client/vendor/noble-hashes/scrypt.js';
  const {scryptAsync} = (await import(
    moduleUrl
  )) as typeof import('@noble/hashes/scrypt.js');
  try {
    // The existing server format uses UTF-8 bytes of the hex salt, not decoded bytes.
    return hex(
      await scryptAsync(bytes, utf8(salt), {
        N: 16384,
        r: 8,
        p: 1,
        dkLen: 64,
        maxmem: 32 * 1024 * 1024,
      }),
    );
  } finally {
    bytes.fill(0);
  }
}
