import type {SerializedError} from '#client/shared/errors.js';
import type {Bytes, TransformOptions} from '#client/shared/types.js';

export type BlockWorkerRequest =
  | {op: 'init'; key: Bytes; options: TransformOptions; decrypt: boolean}
  | {op: 'block'; index: number; block: Bytes; previous?: Bytes};

export type BlockWorkerReply =
  {index: number; block: Bytes} | {error: SerializedError};

export interface BlockWorkerPort {
  postMessage(message: BlockWorkerRequest): void;
  terminate(): void;
  onmessage: ((event: MessageEvent<BlockWorkerReply>) => void) | null;
  onerror: ((event: ErrorEvent) => void) | null;
  onmessageerror: ((event: MessageEvent) => void) | null;
}
