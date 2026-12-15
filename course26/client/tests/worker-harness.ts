import {parentPort, workerData} from 'node:worker_threads';
import type {WorkerReply} from '#client/shared/types.js';
if (!parentPort) {
  throw new Error('Worker harness must run in a worker thread');
}
const port = parentPort;
const scope = globalThis as unknown as {
  onmessage: ((event: {data: unknown}) => void) | null;
  postMessage(message: WorkerReply): void;
};
scope.onmessage = null;
scope.postMessage = message => port.postMessage(message);
await import(
  workerData === 'key'
    ? '#client/workers/key-worker.js'
    : workerData === 'block'
      ? '#client/workers/block-worker.js'
      : '#client/workers/message-worker.js'
);
port.on('message', (data: unknown) => scope.onmessage?.({data}));
