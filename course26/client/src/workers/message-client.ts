import {canParallelize} from '#client/crypto/independent-blocks.js';
import {openBlocks, sealBlocks} from '#client/crypto/message-blocks.js';
import type {BlockExecution} from '#client/crypto/block-execution.js';
import {WorkerError} from '#client/shared/errors.js';
import {BlockWorkerPool} from '#client/workers/block-worker-pool.js';
import {WorkerClient} from '#client/workers/worker-client.js';
import type {
  MessageTask,
  MessageWorkerRequest,
  WorkerResults,
  Progress,
  EncryptedMessageFragment,
} from '#client/shared/types.js';

function consume(task: Promise<void>, signal?: AbortSignal): Promise<void> {
  if (!signal) {
    return task;
  }
  return new Promise((resolve, reject) => {
    const abort = () => reject(signal.reason);
    task
      .then(resolve, reject)
      .finally(() => signal.removeEventListener('abort', abort));
    if (signal.aborted) {
      abort();
    } else {
      signal.addEventListener('abort', abort, {once: true});
    }
  });
}

export class MessageClient {
  constructor(
    private readonly execution: (
      signal?: AbortSignal,
    ) => BlockExecution = signal => ({
      signal,
      create: (key, options, decrypt) =>
        new BlockWorkerPool(key, options, decrypt, signal),
    }),
    private readonly sequential = new WorkerClient<MessageWorkerRequest>(
      '/workers/message-worker.js',
    ),
  ) {}

  readonly run: MessageTask = async <M extends MessageWorkerRequest>(
    message: M,
    signal?: AbortSignal,
    progress?: Progress,
    onBlock?: (block: EncryptedMessageFragment) => Promise<void>,
  ) => {
    signal?.throwIfAborted();
    if (!canParallelize(message.config.mode, message.op === 'openBlocks')) {
      return this.sequential.run(message, signal, progress, onBlock);
    }
    const execution = this.execution(signal);
    if (message.op === 'openBlocks') {
      const result = await openBlocks(
        message.blocks,
        message.key,
        message.config,
        message.expected,
        progress,
        execution,
      );
      signal?.throwIfAborted();
      return result as WorkerResults[M['op']];
    }
    if (!onBlock) {
      throw new WorkerError('Не задан обработчик блока');
    }
    const stream = sealBlocks(
      message.data,
      message.meta,
      message.key,
      message.config,
      message.address,
      progress,
      execution,
    );
    try {
      while (true) {
        signal?.throwIfAborted();
        const next = await stream.next();
        signal?.throwIfAborted();
        if (next.done) {
          return next.value as WorkerResults[M['op']];
        }
        await consume(onBlock(next.value), signal);
      }
    } finally {
      await stream.return({parts: 0});
    }
  };
}
