import {toJson} from '@bufbuild/protobuf';
import type {DescMethodUnary} from '@bufbuild/protobuf';
import {Code, ConnectError} from '@connectrpc/connect';
import {createGrpcWebTransport} from '@connectrpc/connect-web';
import {RpcError, ProtocolError, HttpError} from '#client/shared/errors.js';
export {RpcError} from '#client/shared/errors.js';
import {rpcMethods} from '#client/rpc/rpc-methods.js';
import type {Route, RpcRequests, RpcReplies} from '#client/shared/types.js';

export interface RpcOptions {
  token?: string | null;
  cookie?: boolean;
  user?: string | null;
  signal?: AbortSignal;
  base?: string;
  fetch?: typeof globalThis.fetch;
}

export async function rpc<K extends Route>(
  route: K,
  body: RpcRequests[K],
  {
    token,
    cookie = false,
    user,
    signal,
    base = '/',
    fetch: fetcher = globalThis.fetch,
  }: RpcOptions = {},
): Promise<RpcReplies[K]> {
  const method: DescMethodUnary = rpcMethods[route];
  if (!method) {
    throw new ProtocolError('Unknown RPC');
  }
  signal?.throwIfAborted();
  const transport = createGrpcWebTransport({
    baseUrl: base,
    useBinaryFormat: true,
    fetch: async (input, init) => {
      try {
        const response = await fetcher(input, {
          ...init,
          credentials: cookie ? 'same-origin' : 'omit',
        });
        if (!response.ok) {
          throw new HttpError(response.status);
        }
        return response;
      } catch (error) {
        // Preserve the existing retry policy for an interrupted network request.
        if (error instanceof TypeError && !signal?.aborted) {
          throw new ConnectError(
            error.message,
            Code.Unavailable,
            undefined,
            undefined,
            error,
          );
        }
        throw error;
      }
    },
  });
  const headers = new Headers();
  if (cookie) {
    headers.set('X-Course26-Auth', 'cookie');
    if (user) {
      headers.set('X-Course26-User', user);
    }
  } else if (token) {
    headers.set('Authorization', 'Bearer ' + token);
  }
  try {
    const response = await transport.unary(
      method,
      signal,
      undefined,
      headers,
      body,
    );
    // Keep protobuf metadata out of application models and IndexedDB records.
    const result = toJson(method.output, response.message, {
      alwaysEmitImplicit: true,
    }) as Record<string, unknown>;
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
    return result as unknown as RpcReplies[K];
  } catch (error) {
    signal?.throwIfAborted();
    if (error instanceof ConnectError) {
      if (error.cause instanceof HttpError) {
        throw error.cause;
      }
      if (error.code === Code.Canceled) {
        throw new DOMException(error.rawMessage, 'AbortError');
      }
      throw new RpcError(error.rawMessage, error.code);
    }
    throw error;
  }
}
