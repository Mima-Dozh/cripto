import {deserializeError, WorkerError} from '#client/shared/errors.js';
import type {BlockExecutor} from '#client/crypto/block-execution.js';
import type {Bytes, TransformOptions} from '#client/shared/types.js';
import type {BlockWorkerPort} from '#client/workers/block-protocol.js';

export const MAX_BLOCK_WORKERS = 4;
export function blockWorkerCount(
  concurrency = globalThis.navigator?.hardwareConcurrency ?? 2,
): number {
  return Number.isFinite(concurrency)
    ? Math.max(1, Math.min(MAX_BLOCK_WORKERS, Math.floor(concurrency)))
    : 2;
}

interface Slot {
  worker: BlockWorkerPort;
  job?: {
    index: number;
    resolve(block: Bytes): void;
    reject(error: unknown): void;
  };
}

export class BlockWorkerPool implements BlockExecutor {
  readonly size: number;
  private readonly slots: Slot[] = [];
  private stopped = false;
  private failure: unknown;
  private readonly abort = () =>
    this.stop(this.signal?.reason ?? new DOMException('Отмена', 'AbortError'));

  constructor(
    key: Bytes,
    options: TransformOptions,
    decrypt: boolean,
    private readonly signal?: AbortSignal,
    createWorker: () => BlockWorkerPort = () =>
      new Worker('/workers/block-worker.js', {type: 'module'}),
    concurrency = blockWorkerCount(),
  ) {
    this.size = blockWorkerCount(concurrency);
    signal?.throwIfAborted();
    signal?.addEventListener('abort', this.abort, {once: true});
    try {
      for (let index = 0; index < this.size; index++) {
        const worker = createWorker();
        const slot: Slot = {worker};
        this.slots.push(slot);
        worker.onmessage = ({data}) => {
          if (this.stopped) {
            return;
          }
          if ('error' in data) {
            this.stop(deserializeError(data.error));
            return;
          }
          const job = slot.job;
          if (
            !job ||
            data.index !== job.index ||
            !(data.block instanceof Uint8Array) ||
            data.block.length !== 16
          ) {
            this.stop(new WorkerError('Неверный ответ обработчика блока'));
            return;
          }
          slot.job = undefined;
          job.resolve(data.block);
        };
        worker.onerror = event =>
          this.stop(
            new WorkerError(event.message || 'Ошибка обработчика блока'),
          );
        worker.onmessageerror = () =>
          this.stop(new WorkerError('Не удалось прочитать блок'));
        worker.postMessage({op: 'init', key, options, decrypt});
      }
    } catch (error) {
      this.stop(error);
      throw error;
    }
  }

  transform(index: number, block: Bytes, previous?: Bytes): Promise<Bytes> {
    return new Promise((resolve, reject) => {
      if (this.stopped) {
        reject(this.failure);
        return;
      }
      const slot = this.slots.find(slot => !slot.job);
      if (!slot) {
        reject(new WorkerError('Все обработчики блоков заняты'));
        return;
      }
      slot.job = {index, resolve, reject};
      try {
        slot.worker.postMessage({op: 'block', index, block, previous});
      } catch (error) {
        this.stop(error);
      }
    });
  }

  dispose(): void {
    this.stop(new DOMException('Обработка завершена', 'AbortError'));
  }

  private stop(error: unknown): void {
    if (this.stopped) {
      return;
    }
    this.stopped = true;
    this.failure = error;
    this.signal?.removeEventListener('abort', this.abort);
    for (const slot of this.slots) {
      slot.worker.onmessage = null;
      slot.worker.onerror = null;
      slot.worker.onmessageerror = null;
      slot.worker.terminate();
      slot.job?.reject(error);
      slot.job = undefined;
    }
  }
}
