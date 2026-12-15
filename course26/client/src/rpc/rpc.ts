import {RpcError, ProtocolError, HttpError} from '#client/shared/errors.js';
export {RpcError} from '#client/shared/errors.js';
import {
  schema,
  methods,
  requestTypes,
  responseTypes,
  services,
} from '#client/rpc/rpc-schema.js';
import type {
  Bytes,
  Route,
  RpcRequests,
  RpcReplies,
} from '#client/shared/types.js';
type SchemaName = keyof typeof schema;
type WireObject = Record<string, unknown>;
const encoder = new TextEncoder();
const decoder = new TextDecoder();
function varint(n: number): number[] {
  const bytes: number[] = [];
  do {
    const b = n & 127;
    n = Math.floor(n / 128);
    bytes.push(b | (n ? 128 : 0));
  } while (n);
  return bytes;
}
function schemaName(value: string): SchemaName {
  if (!(value in schema)) {
    throw new ProtocolError('Unknown protobuf type');
  }
  return value as SchemaName;
}
export function encode(type: SchemaName, value: object): Bytes {
  const bytes: number[] = [];
  const object = value as WireObject;
  Object.entries(schema[type]).forEach(([key, spec], i) => {
    if (object[key] === undefined || object[key] === null) {
      return;
    }
    const repeated = spec.endsWith('[]');
    const kind = spec.replace('[]', '');
    const items = repeated ? object[key] : [object[key]];
    if (!Array.isArray(items)) {
      throw new ProtocolError('Expected repeated field: ' + key);
    }
    for (const item of items as unknown[]) {
      const scalar = kind === 'bool' || kind === 'uint32';
      bytes.push(...varint((i + 1) * 8 + (scalar ? 0 : 2)));
      if (scalar) {
        if (kind === 'bool' && typeof item !== 'boolean') {
          throw new ProtocolError('Invalid bool: ' + key);
        }
        if (
          kind === 'uint32' &&
          (typeof item !== 'number' ||
            !Number.isInteger(item) ||
            item < 0 ||
            item > 0xffffffff)
        ) {
          throw new ProtocolError('Invalid uint32: ' + key);
        }
        bytes.push(...varint(Number(item)));
      } else {
        let data: Bytes;
        if (kind === 'string') {
          if (typeof item !== 'string') {
            throw new ProtocolError('Invalid string: ' + key);
          }
          data = encoder.encode(item);
        } else {
          if (typeof item !== 'object' || item === null) {
            throw new ProtocolError('Invalid message: ' + key);
          }
          data = encode(schemaName(kind), item);
        }
        bytes.push(...varint(data.length));
        for (const b of data) {
          bytes.push(b);
        }
      }
    }
  });
  return new Uint8Array(bytes);
}
export function decode(type: SchemaName, bytes: Bytes): WireObject {
  let offset = 0;
  const fields = Object.entries(schema[type]);
  const result: WireObject = {};
  for (const [key, spec] of fields) {
    if (spec.endsWith('[]')) {
      result[key] = [];
    }
  }
  function readVarint(): number {
    let n = 0;
    let scale = 1;
    for (let i = 0; i < 10; i++) {
      if (offset >= bytes.length) {
        throw new ProtocolError('Truncated protobuf');
      }
      const b = bytes[offset++];
      n += (b & 127) * scale;
      if (!(b & 128)) {
        return n;
      }
      scale *= 128;
    }
    throw new ProtocolError('Invalid varint');
  }
  while (offset < bytes.length) {
    const tag = readVarint();
    const wire = tag % 8;
    const field = fields[Math.floor(tag / 8) - 1];
    let raw: number | Bytes;
    if (wire === 0) {
      raw = readVarint();
    } else if (wire === 2) {
      const n = readVarint();
      if (offset + n > bytes.length) {
        throw new ProtocolError('Truncated protobuf');
      }
      raw = bytes.subarray(offset, offset + n);
      offset += n;
    } else if (wire === 1 || wire === 5) {
      offset += wire === 1 ? 8 : 4;
      if (offset > bytes.length) {
        throw new ProtocolError('Truncated protobuf');
      }
      continue;
    } else {
      throw new ProtocolError('Invalid protobuf wire type');
    }
    if (!field) {
      continue;
    }
    const [key, spec] = field;
    const kind = spec.replace('[]', '');
    let value: unknown;
    if (kind === 'bool' || kind === 'uint32') {
      if (typeof raw !== 'number') {
        throw new ProtocolError('Invalid field wire type');
      }
      value = kind === 'bool' ? Boolean(raw) : raw;
    } else {
      if (typeof raw === 'number') {
        throw new ProtocolError('Invalid field wire type');
      }
      value =
        kind === 'string' ? decoder.decode(raw) : decode(schemaName(kind), raw);
    }
    if (spec.endsWith('[]')) {
      (result[key] as unknown[]).push(value);
    } else {
      result[key] = value;
    }
  }
  return result;
}
export function frame(data: Bytes): Bytes {
  const bytes = new Uint8Array(data.length + 5);
  new DataView(bytes.buffer).setUint32(1, data.length);
  bytes.set(data, 5);
  return bytes;
}
export interface RpcOptions {
  token?: string | null;
  cookie?: boolean;
  user?: string | null;
  signal?: AbortSignal;
  base?: string;
}
export async function rpc<K extends Route>(
  route: K,
  body: RpcRequests[K],
  {token, cookie = false, user, signal, base = ''}: RpcOptions = {},
): Promise<RpcReplies[K]> {
  if (!methods[route]) {
    throw new ProtocolError('Unknown RPC');
  }
  const response = await fetch(
    base + '/course26.' + services[route] + '/' + methods[route],
    {
      method: 'POST',
      credentials: cookie ? 'same-origin' : 'omit',
      headers: {
        'Content-Type': 'application/grpc-web+proto',
        'X-Grpc-Web': '1',
        ...(cookie ? {'X-Course26-Auth': 'cookie'} : {}),
        ...(cookie && user ? {'X-Course26-User': user} : {}),
        ...(token ? {Authorization: 'Bearer ' + token} : {}),
      },
      body: frame(encode(requestTypes[route], body)),
      signal,
    },
  );
  if (!response.ok) {
    throw new HttpError(response.status);
  }
  const bytes = new Uint8Array(await response.arrayBuffer());
  let offset = 0;
  let result: WireObject | undefined;
  let status: Record<string, string> | undefined;
  while (offset < bytes.length) {
    if (offset + 5 > bytes.length) {
      throw new ProtocolError('Truncated gRPC-Web frame');
    }
    const flag = bytes[offset];
    const n = new DataView(
      bytes.buffer,
      bytes.byteOffset + offset + 1,
      4,
    ).getUint32(0);
    offset += 5;
    if (offset + n > bytes.length) {
      throw new ProtocolError('Truncated gRPC-Web body');
    }
    const data = bytes.subarray(offset, offset + n);
    offset += n;
    if (status) {
      throw new ProtocolError('Unexpected frame after trailers');
    }
    if (flag === 128) {
      status = Object.fromEntries(
        decoder
          .decode(data)
          .trim()
          .split('\r\n')
          .map(line => {
            const i = line.indexOf(':');
            return [line.slice(0, i), line.slice(i + 1).trim()];
          }),
      );
    } else if (flag === 0 && result === undefined) {
      result = decode(responseTypes[route], data);
    } else {
      throw new ProtocolError('Invalid unary gRPC-Web response');
    }
  }
  if (!status || !/^\d+$/.test(status['grpc-status'])) {
    throw new ProtocolError('Missing gRPC status');
  }
  const code = Number(status['grpc-status']);
  if (code) {
    throw new RpcError(
      decodeURIComponent(status['grpc-message'] || 'RPC failed'),
      code,
    );
  }
  if (result === undefined) {
    throw new ProtocolError('Missing gRPC response');
  }
  if (route === 'room/message-status') {
    for (const field of [
      'parts',
      'acceptedParts',
      'sentParts',
      'deliveredParts',
    ]) {
      result[field] ??= 0;
    }
  }
  if (route === 'room/receive' && !result.message) {
    result.message = null;
  }
  // The decoder enforces wire types from the shared schema; RPC supplies semantic fields.
  return result as unknown as RpcReplies[K];
}
