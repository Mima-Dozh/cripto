import type {Bytes, TransformOptions} from '#client/shared/types.js';

export interface BlockExecutor {
  readonly size: number;
  transform(index: number, block: Bytes, previous?: Bytes): Promise<Bytes>;
  dispose(): void;
}

export interface BlockExecution {
  create(
    key: Bytes,
    options: TransformOptions,
    decrypt: boolean,
  ): BlockExecutor;
  signal?: AbortSignal;
}

// Keep only a fixed window of jobs, and release results in message order.
export async function* orderedBlocks(
  count: number,
  width: number,
  transform: (index: number) => Promise<Bytes>,
  signal?: AbortSignal,
): AsyncGenerator<Bytes> {
  const pending = new Map<number, Promise<{block: Bytes} | {error: unknown}>>();
  let next = 0;
  for (let index = 0; index < count; index++) {
    signal?.throwIfAborted();
    while (next < count && pending.size < width) {
      const job = next++;
      // Observe all failures immediately, including later jobs waiting their turn.
      pending.set(
        job,
        Promise.resolve()
          .then(() => transform(job))
          .then(
            block => ({block}),
            (error: unknown) => ({error}),
          ),
      );
    }
    const result = await pending.get(index)!;
    signal?.throwIfAborted();
    if ('error' in result) {
      throw result.error;
    }
    yield result.block;
    pending.delete(index);
  }
}
