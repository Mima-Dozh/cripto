import test from 'node:test';
import assert from 'node:assert/strict';
import {rpc, RpcError} from '#client/rpc/rpc.js';
import {HttpError} from '#client/shared/errors.js';
import {decode, encode, frame} from './protobuf.ts';

function reply(type: string, value: object): Response {
  const message = frame(encode(type, value));
  const trailer = frame(new TextEncoder().encode('grpc-status: 0\r\n'));
  trailer[0] = 128;
  const bytes = new Uint8Array(message.length + trailer.length);
  bytes.set(message);
  bytes.set(trailer, message.length);
  return new Response(bytes, {
    headers: {'Content-Type': 'application/grpc-web+proto'},
  });
}

await test('Connect-Web sends generated protobuf and cookie metadata without a bearer token', async () => {
  const result = await rpc(
    'login',
    {login: 'alice', hash: 'hash'},
    {
      base: 'https://chat.example',
      cookie: true,
      token: 'must-not-be-sent',
      fetch: async (url, init) => {
        assert.equal(url, 'https://chat.example/course26.Auth/Login');
        assert.equal(init?.credentials, 'same-origin');
        const headers = new Headers(init?.headers);
        assert.equal(headers.get('X-Course26-Auth'), 'cookie');
        assert.equal(headers.get('Authorization'), null);
        assert.equal(headers.get('Content-Type'), 'application/grpc-web+proto');
        const bytes = new Uint8Array(
          await new Response(init?.body).arrayBuffer(),
        );
        assert.deepEqual(decode('LoginRequest', bytes.subarray(5)), {
          login: 'alice',
          hash: 'hash',
        });
        return reply('LoginResponse', {user: 'alice', token: ''});
      },
    },
  );
  assert.deepEqual(result, {user: 'alice', token: ''});
});

await test('Connect-Web preserves bearer credentials, account binding and empty receive results', async () => {
  const fetcher: typeof fetch = async (_url, init) => {
    const headers = new Headers(init?.headers);
    assert.equal(init?.credentials, 'omit');
    assert.equal(headers.get('Authorization'), 'Bearer token');
    return reply('RoomReceiveResponse', {});
  };
  assert.deepEqual(
    await rpc(
      'room/receive',
      {room: 'room'},
      {base: 'https://chat.example', token: 'token', fetch: fetcher},
    ),
    {message: null},
  );
  await rpc(
    'room/ack',
    {room: 'room', receipt: 'receipt'},
    {
      base: 'https://chat.example',
      cookie: true,
      user: 'alice',
      fetch: async (_url, init) => {
        assert.equal(
          new Headers(init?.headers).get('X-Course26-User'),
          'alice',
        );
        return reply('RoomAckResponse', {ok: true});
      },
    },
  );
});

await test('Connect-Web preserves gRPC errors and retryable network/HTTP failures', async () => {
  await assert.rejects(
    rpc(
      'state',
      {},
      {
        base: 'https://chat.example',
        fetch: async () =>
          new Response(null, {
            headers: {
              'Content-Type': 'application/grpc-web+proto',
              'grpc-status': '16',
              'grpc-message': encodeURIComponent('Нужен вход'),
            },
          }),
      },
    ),
    (error: unknown) =>
      error instanceof RpcError &&
      error.code === 16 &&
      error.message === 'Нужен вход',
  );
  await assert.rejects(
    rpc(
      'state',
      {},
      {
        base: 'https://chat.example',
        fetch: async () => {
          throw new TypeError('Network unavailable');
        },
      },
    ),
    (error: unknown) => error instanceof RpcError && error.code === 14,
  );
  await assert.rejects(
    rpc(
      'state',
      {},
      {
        base: 'https://chat.example',
        fetch: async () => new Response(null, {status: 503}),
      },
    ),
    (error: unknown) => error instanceof HttpError && error.status === 503,
  );
});

await test('Connect-Web propagates cancellation to fetch and keeps AbortError for the UI', async () => {
  const controller = new AbortController();
  let started!: () => void;
  const ready = new Promise<void>(resolve => {
    started = resolve;
  });
  const pending = rpc(
    'state',
    {},
    {
      base: 'https://chat.example',
      signal: controller.signal,
      fetch: async (_url, init) =>
        new Promise<Response>((_resolve, reject) => {
          init?.signal?.addEventListener(
            'abort',
            () => reject(init.signal?.reason),
            {once: true},
          );
          started();
        }),
    },
  );
  await ready;
  controller.abort();
  await assert.rejects(
    pending,
    (error: unknown) => error instanceof Error && error.name === 'AbortError',
  );
});

await test('Connect-Web rejects a response without a final gRPC status', async () => {
  await assert.rejects(
    rpc(
      'state',
      {},
      {
        base: 'https://chat.example',
        fetch: async () =>
          new Response(frame(encode('StateResponse', {})), {
            headers: {'Content-Type': 'application/grpc-web+proto'},
          }),
      },
    ),
    (error: unknown) => error instanceof RpcError,
  );
});
