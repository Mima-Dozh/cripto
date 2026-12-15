import {serializeError, StateError} from '#client/shared/errors.js';
import type {
  Progress,
  WorkerReply,
  WorkerRequest,
  WorkerResults,
  EncryptedMessageFragment,
} from '#client/shared/types.js';

type BlockStream = AsyncGenerator<
  EncryptedMessageFragment,
  {parts: number},
  void
>;

// A streaming worker waits for the caller's confirmation before encrypting the next block.
export function serve<Q extends WorkerRequest>(
  handle: (
    message: Q,
    progress: Progress,
  ) => WorkerResults[Q['op']] | Promise<WorkerResults[Q['op']]> | BlockStream,
) {
  const scope = globalThis as unknown as {
    onmessage:
      ((event: MessageEvent<Q | {continue: true}>) => Promise<void>) | null;
    postMessage(message: WorkerReply): void;
  };
  let stream: BlockStream | undefined;
  let busy = false;
  async function next() {
    const item = await stream!.next();
    if (item.done) {
      stream = undefined;
      scope.postMessage({result: item.value});
    } else {
      scope.postMessage({block: item.value});
    }
  }
  scope.onmessage = async ({data}) => {
    try {
      if (busy) {
        throw new StateError('Worker уже выполняет операцию');
      }
      busy = true;
      if ('continue' in data) {
        if (!stream) {
          throw new StateError('Нет активной передачи');
        }
        await next();
      } else {
        if (stream) {
          throw new StateError('Передача ещё не завершена');
        }
        const result = await handle(data, value =>
          scope.postMessage({progress: value}),
        );
        if (
          typeof result === 'object' &&
          result !== null &&
          Symbol.asyncIterator in result
        ) {
          stream = result;
          await next();
        } else {
          scope.postMessage({result});
        }
      }
    } catch (error) {
      scope.postMessage({error: serializeError(error)});
    } finally {
      busy = false;
    }
  };
}
