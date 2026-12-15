import {independentBlockTransform} from '#client/crypto/independent-blocks.js';
import {serializeError, WorkerError} from '#client/shared/errors.js';
import type {
  BlockWorkerRequest,
  BlockWorkerReply,
} from '#client/workers/block-protocol.js';

let transform: ReturnType<typeof independentBlockTransform> | undefined;
globalThis.onmessage = ({data}: MessageEvent<BlockWorkerRequest>) => {
  let reply: BlockWorkerReply;
  try {
    if (data.op === 'init') {
      if (transform) {
        throw new WorkerError('Worker уже инициализирован');
      }
      transform = independentBlockTransform(
        data.key,
        data.options,
        data.decrypt,
      );
      return;
    }
    if (data.op !== 'block' || !transform) {
      throw new WorkerError('Worker не готов к обработке блока');
    }
    reply = {
      index: data.index,
      block: transform(data.index, data.block, data.previous),
    };
  } catch (error) {
    reply = {error: serializeError(error)};
  }
  globalThis.postMessage(reply);
};
