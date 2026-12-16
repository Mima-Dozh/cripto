import {create, fromBinary, toBinary, toJson} from '@bufbuild/protobuf';
import type {DescMessage} from '@bufbuild/protobuf';
import {rpcMethods} from '#client/rpc/rpc-methods.js';

const messages = new Map(
  Object.values(rpcMethods)
    .flatMap(method => [method.input, method.output])
    .map(message => [message.name, message]),
);
function descriptor(name: string): DescMessage {
  const message = messages.get(name);
  if (!message) {
    throw new Error('Unknown test message: ' + name);
  }
  return message;
}
export function encode(name: string, value: object): Uint8Array<ArrayBuffer> {
  const message = descriptor(name);
  return new Uint8Array(
    toBinary(message, create(message, value as Record<string, unknown>)),
  );
}
export function decode(
  name: string,
  bytes: Uint8Array,
): Record<string, unknown> {
  const message = descriptor(name);
  return toJson(message, fromBinary(message, bytes), {
    alwaysEmitImplicit: true,
  }) as Record<string, unknown>;
}
// Raw framing is only needed to exercise invalid requests against the server.
export function frame(data: Uint8Array): Uint8Array<ArrayBuffer> {
  const bytes = new Uint8Array(data.length + 5);
  new DataView(bytes.buffer).setUint32(1, data.length);
  bytes.set(data, 5);
  return bytes;
}
export async function grpcStatus(response: Response): Promise<number> {
  const status = response.headers.get('grpc-status');
  if (status !== null) {
    return Number(status);
  }
  const body = await response.text();
  const match = /grpc-status:\s*(\d+)/.exec(body);
  if (!match) {
    throw new Error('Missing gRPC status: ' + body);
  }
  return Number(match[1]);
}
