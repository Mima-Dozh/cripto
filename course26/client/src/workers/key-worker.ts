import {newKey, derive, fingerprint} from '#client/crypto/diffie-hellman.js';
import {ValidationError} from '#client/shared/errors.js';
import {serve} from '#client/workers/worker-runtime.js';
import type {KeyWorkerRequest} from '#client/shared/types.js';

serve<KeyWorkerRequest>(async message => {
  switch (message.op) {
    case 'newKey':
      return newKey(message.parameters);
    case 'derive':
      return {
        key: await derive(
          message.privateKey,
          message.peer,
          message.context,
          message.parameters,
        ),
        fingerprint: await fingerprint(
          message.publicKey,
          message.peer,
          message.context,
        ),
      };
    default:
      throw new ValidationError('Неизвестная операция обмена ключами');
  }
});
