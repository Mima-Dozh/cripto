import {deserializeError, WorkerError} from '#client/shared/errors.js';
import type {
  Progress,
  WorkerRequest,
  WorkerReply,
  WorkerResults,
  EncryptedMessageFragment,
} from '#client/shared/types.js';

export class WorkerClient<Q extends WorkerRequest> {
  constructor(private readonly url: string) {}

  run<M extends Q>(
    message: M,
    signal?: AbortSignal,
    progress: Progress = () => {},
    onBlock?: (block: EncryptedMessageFragment) => Promise<void>,
  ): Promise<WorkerResults[M['op']]> {
    return new Promise((resolve, reject) => {
      signal?.throwIfAborted();
      const worker = new Worker(this.url, {type: 'module'});
      let settled = false;
      const done = () => {
        settled = true;
        signal?.removeEventListener('abort', abort);
        worker.terminate();
      };
      const abort = () => {
        done();
        reject(signal?.reason ?? new DOMException('Отмена', 'AbortError'));
      };
      signal?.addEventListener('abort', abort, {once: true});
      worker.onmessage = ({data}: MessageEvent<WorkerReply>) => {
        if (settled) {
          return;
        }
        if ('block' in data) {
          if (!onBlock) {
            done();
            reject(new WorkerError('Не задан обработчик блока'));
            return;
          }
          Promise.resolve()
            .then(() => onBlock(data.block))
            .then(() => {
              if (!settled) {
                worker.postMessage({continue: true});
              }
            })
            .catch(error => {
              done();
              reject(error);
            });
          return;
        }
        if ('progress' in data) {
          progress(data.progress);
          return;
        }
        done();
        if ('error' in data) {
          reject(deserializeError(data.error));
        } else {
          resolve(data.result as WorkerResults[M['op']]);
        }
      };
      worker.onerror = event => {
        done();
        reject(
          new WorkerError(event.message || 'Ошибка криптографического модуля'),
        );
      };
      worker.onmessageerror = () => {
        done();
        reject(
          new WorkerError(
            'Не удалось прочитать ответ криптографического модуля',
          ),
        );
      };
      try {
        worker.postMessage(message);
      } catch (error) {
        done();
        reject(error);
      }
    });
  }
}
