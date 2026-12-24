interface SendTask {
  label: string;
  controller: AbortController;
  run: (signal: AbortSignal) => Promise<void>;
  resolve: () => void;
  reject: (error: unknown) => void;
}

interface RoomQueue {
  active?: SendTask;
  waiting: SendTask[];
}

// Whole messages are FIFO within a room; each message still sends blocks in parallel.
export class MessageSendQueue {
  private readonly queues = new Map<string, RoomQueue>();

  constructor(private readonly changed: () => void = () => {}) {}

  rooms(): string[] {
    return [...this.queues.keys()];
  }

  entries(room: string): {label: string; active: boolean}[] {
    const queue = this.queues.get(room);
    if (!queue) {
      return [];
    }
    return [
      ...(queue.active ? [{label: queue.active.label, active: true}] : []),
      ...queue.waiting.map(task => ({label: task.label, active: false})),
    ];
  }

  enqueue(
    room: string,
    label: string,
    run: (signal: AbortSignal) => Promise<void>,
  ): Promise<void> {
    return new Promise((resolve, reject) => {
      const queue = this.queues.get(room) ?? {waiting: []};
      this.queues.set(room, queue);
      queue.waiting.push({
        label,
        run,
        resolve,
        reject,
        controller: new AbortController(),
      });
      this.changed();
      void this.drain(room, queue);
    });
  }

  cancel(room: string): void {
    const queue = this.queues.get(room);
    if (!queue) {
      return;
    }
    const reason = new DOMException('Отправка отменена', 'AbortError');
    for (const task of queue.waiting.splice(0)) {
      task.controller.abort(reason);
      task.reject(reason);
    }
    // Keep the active slot until its RPCs and server cancellation have settled.
    queue.active?.controller.abort(reason);
    this.changed();
  }

  cancelAll(): void {
    for (const room of this.rooms()) {
      this.cancel(room);
    }
  }

  private async drain(room: string, queue: RoomQueue): Promise<void> {
    if (queue.active) {
      return;
    }
    let task: SendTask | undefined;
    while ((task = queue.waiting.shift())) {
      queue.active = task;
      this.changed();
      try {
        task.controller.signal.throwIfAborted();
        await task.run(task.controller.signal);
        task.controller.signal.throwIfAborted();
        task.resolve();
      } catch (error) {
        task.reject(error);
      } finally {
        queue.active = undefined;
        this.changed();
      }
    }
    this.queues.delete(room);
  }
}
