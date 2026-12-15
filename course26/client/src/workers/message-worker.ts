import {openBlocks, sealBlocks} from '#client/crypto/message-blocks.js';
import {ValidationError} from '#client/shared/errors.js';
import {serve} from '#client/workers/worker-runtime.js';
import type {MessageWorkerRequest} from '#client/shared/types.js';

serve<MessageWorkerRequest>((message, progress) => {
  switch (message.op) {
    case 'sealBlocks':
      return sealBlocks(
        message.data,
        message.meta,
        message.key,
        message.config,
        message.address,
        progress,
      );
    case 'openBlocks':
      return openBlocks(
        message.blocks,
        message.key,
        message.config,
        message.expected,
        progress,
      );
    default:
      throw new ValidationError('Неизвестная операция шифрования сообщения');
  }
});
