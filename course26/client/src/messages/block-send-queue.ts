import type {EncryptedMessageFragment} from '#client/shared/types.js';

// Includes the block currently being sent: at most 512 bytes of queued ciphertext.
export const MAX_PENDING_BLOCKS = 32;

export class BlockSendQueue {
  private tail: Promise<void> = Promise.resolve();
  private readonly pending = new Set<Promise<void>>();

  constructor(
    private readonly send: (block: EncryptedMessageFragment) => Promise<void>,
    private readonly controller: AbortController,
  ) {}

  async enqueue(block: EncryptedMessageFragment): Promise<void> {
    this.controller.signal.throwIfAborted();
    // Network requests stay ordered, while the producer can encrypt ahead.
    const task = this.tail.then(async () => {
      this.controller.signal.throwIfAborted();
      await this.send(block);
    });
    this.tail = task;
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

  async drain(): Promise<void> {
    await this.tail;
    this.controller.signal.throwIfAborted();
  }
}
