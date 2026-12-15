import test from 'node:test';
import assert from 'node:assert/strict';
import {
  AppError,
  CryptoError,
  IntegrityError,
  RpcError,
  HttpError,
  WorkerError,
  serializeError,
  deserializeError,
  isAbortError,
} from '#client/shared/errors.js';

await test('Error transport preserves subclasses and protocol status', () => {
  for (const source of [
    new IntegrityError('Нарушена целостность сообщения'),
    new RpcError('Требуется вход', 16),
    new HttpError(503),
  ]) {
    const restored = deserializeError(structuredClone(serializeError(source)));
    assert.ok(restored instanceof source.constructor);
    assert.ok(restored instanceof AppError);
    assert.equal(restored.message, source.message);
    if (source instanceof RpcError) {
      assert.ok(restored instanceof RpcError);
      assert.equal(restored.code, 16);
    }
    if (source instanceof HttpError) {
      assert.ok(restored instanceof HttpError);
      assert.equal(restored.status, 503);
    }
    if (source instanceof IntegrityError) {
      assert.ok(restored instanceof CryptoError);
    }
  }
});

await test('Error transport handles native errors and cancellation', () => {
  const restored = deserializeError(serializeError(new Error('Worker failed')));
  assert.ok(restored instanceof WorkerError);
  assert.equal(restored.message, 'Worker failed');
  assert.ok(
    isAbortError(
      deserializeError(
        serializeError(new DOMException('Отмена', 'AbortError')),
      ),
    ),
  );
  assert.ok(
    deserializeError({name: 'UnknownError', message: 'Unknown'}) instanceof
      WorkerError,
  );
});
