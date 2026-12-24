import test from 'node:test';
import assert from 'node:assert/strict';
import {MessageSendQueue} from '#client/messages/message-send-queue.js';

function gate() {
  let release!: () => void;
  const promise = new Promise<void>(resolve => (release = resolve));
  return {promise, release};
}

await test('Messages in a room wait for the previous file and keep FIFO order', async () => {
  const queue = new MessageSendQueue();
  const reading = gate();
  const accepted = gate();
  const events: string[] = [];
  const first = queue.enqueue('alice-bob', 'file.pdf', async () => {
    events.push('reading');
    await reading.promise;
    events.push('sending');
    await accepted.promise;
    events.push('saved');
  });
  const second = queue.enqueue('alice-bob', 'second', async () => {
    events.push('second');
  });
  const third = queue.enqueue('alice-bob', 'third', async () => {
    events.push('third');
  });
  assert.deepEqual(events, ['reading']);
  assert.deepEqual(queue.entries('alice-bob'), [
    {label: 'file.pdf', active: true},
    {label: 'second', active: false},
    {label: 'third', active: false},
  ]);
  reading.release();
  await reading.promise;
  assert.deepEqual(events, ['reading', 'sending']);
  accepted.release();
  await Promise.all([first, second, third]);
  assert.deepEqual(events, ['reading', 'sending', 'saved', 'second', 'third']);
  assert.deepEqual(queue.rooms(), []);
});

await test('A slow chat does not block messages or cancellation in another chat', async () => {
  const queue = new MessageSendQueue();
  const held = gate();
  const first = queue.enqueue('bob', 'slow', async () => held.promise);
  const waiting = queue.enqueue('bob', 'waiting', async () => {});
  await queue.enqueue('carol', 'fast', async () => {});
  assert.equal(queue.entries('bob').length, 2);
  assert.deepEqual(queue.entries('carol'), []);
  queue.cancel('carol');
  held.release();
  await Promise.all([first, waiting]);
});

await test('Cancel drops waiting messages and waits for active cleanup before a new send', async () => {
  const queue = new MessageSendQueue();
  const cleanup = gate();
  const aborted = gate();
  const events: string[] = [];
  const first = queue.enqueue('room', 'active', async signal => {
    signal.addEventListener('abort', aborted.release, {once: true});
    await aborted.promise;
    events.push('cancelling');
    await cleanup.promise;
    events.push('cancelled');
    signal.throwIfAborted();
  });
  const waiting = queue.enqueue('room', 'waiting', async () => {
    assert.fail('Cancelled waiting message must not run');
  });
  const firstRejected = assert.rejects(first, {name: 'AbortError'});
  const waitingRejected = assert.rejects(waiting, {name: 'AbortError'});
  queue.cancel('room');
  const next = queue.enqueue('room', 'new', async () => {
    events.push('new');
  });
  await waitingRejected;
  assert.deepEqual(events, ['cancelling']);
  cleanup.release();
  await Promise.all([firstRejected, next]);
  assert.deepEqual(events, ['cancelling', 'cancelled', 'new']);
  assert.deepEqual(queue.rooms(), []);
});

await test('A failed message reports its error and the next message can send', async () => {
  const queue = new MessageSendQueue();
  const failure = new Error('RPC failed');
  const first = queue.enqueue('room', 'failed', async () => {
    throw failure;
  });
  let sent = false;
  const second = queue.enqueue('room', 'next', async () => {
    sent = true;
  });
  await assert.rejects(first, error => error === failure);
  await second;
  assert.equal(sent, true);
  assert.deepEqual(queue.rooms(), []);
});

await test('Logout cancellation aborts every room and rejects all waiting tasks', async () => {
  const queue = new MessageSendQueue();
  const tasks: Promise<void>[] = [];
  for (const room of ['bob', 'carol']) {
    tasks.push(
      queue.enqueue(room, 'active', async signal => {
        await new Promise<void>((_resolve, reject) => {
          signal.addEventListener('abort', () => reject(signal.reason), {
            once: true,
          });
        });
      }),
      queue.enqueue(room, 'waiting', async () => assert.fail('Must not run')),
    );
  }
  const rejected = tasks.map(task =>
    assert.rejects(task, {name: 'AbortError'}),
  );
  queue.cancelAll();
  await Promise.all(rejected);
  assert.deepEqual(queue.rooms(), []);
  await queue.enqueue('bob', 'new session', async () => {});
});
