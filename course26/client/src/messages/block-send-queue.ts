import type {EncryptedMessageFragment} from '#client/shared/types.js';

// Includes in-flight blocks: at most 512 bytes of queued ciphertext.
export const MAX_PENDING_BLOCKS = 32;
export const MAX_IN_FLIGHT_BLOCKS = 8;

export class BlockSendQueue {
  private readonly active = new Set<Promise<void>>();
  private readonly pending = new Set<Promise<void>>();

  constructor(
    private readonly send: (block: EncryptedMessageFragment) => Promise<void>,
    private readonly controller: AbortController,
  ) {}

  async enqueue(block: EncryptedMessageFragment): Promise<void> {
    this.controller.signal.throwIfAborted();
    const task = this.dispatch(block);
    this.pending.add(task);
    void task.then(
      () => this.pending.delete(task),
      error => {
        this.pending.delete(task);
        this.controller.abort(error);
      },
    );
    if (this.pending.size >= MAX_PENDING_BLOCKS) {
      await Promise.race(this.pending);
    }
    this.controller.signal.throwIfAborted();
  }

  private async dispatch(block: EncryptedMessageFragment): Promise<void> {
    while (this.active.size >= MAX_IN_FLIGHT_BLOCKS) {
      await Promise.race(this.active);
    }
    this.controller.signal.throwIfAborted();
    const task = Promise.resolve().then(() => {
      this.controller.signal.throwIfAborted();
      return this.send(block);
    });
    this.active.add(task);
    try {
      await task;
    } finally {
      this.active.delete(task);
    }
  }

  async drain(): Promise<void> {
    // Also wait for cancelled requests to settle before reporting failure.
    await Promise.allSettled(this.pending);
    this.controller.signal.throwIfAborted();
  }
}
