/** Base class for errors that the application can report to the user. */
export class AppError extends Error {
  constructor(message: string, options?: ErrorOptions) {
    super(message, options);
    this.name = new.target.name;
  }
}
export class ValidationError extends AppError {}
export class CryptoError extends AppError {}
export class IntegrityError extends CryptoError {}
export class StateError extends AppError {}
export class ProtocolError extends AppError {}
export class StorageError extends AppError {}
export class WorkerError extends AppError {}
export class RpcError extends AppError {
  constructor(
    message: string,
    readonly code: number,
  ) {
    super(message);
  }
}
export class HttpError extends AppError {
  constructor(readonly status: number) {
    super('HTTP ' + status);
  }
}

export const errorMessage = (error: unknown): string =>
  error instanceof Error ? error.message : String(error);
export const isAbortError = (error: unknown): boolean =>
  error instanceof Error && error.name === 'AbortError';

// Structured clone does not preserve custom Error prototypes or custom fields.
// Pass a plain object across the Worker boundary, then restore the subclass.
export interface SerializedError {
  name: string;
  message: string;
  code?: number;
  status?: number;
}
export function serializeError(error: unknown): SerializedError {
  return {
    name:
      error instanceof AppError || isAbortError(error)
        ? (error as Error).name
        : 'WorkerError',
    message: errorMessage(error),
    ...(error instanceof RpcError ? {code: error.code} : {}),
    ...(error instanceof HttpError ? {status: error.status} : {}),
  };
}
export function deserializeError(error: SerializedError): Error {
  switch (error.name) {
    case 'AppError':
      return new AppError(error.message);
    case 'ValidationError':
      return new ValidationError(error.message);
    case 'CryptoError':
      return new CryptoError(error.message);
    case 'IntegrityError':
      return new IntegrityError(error.message);
    case 'StateError':
      return new StateError(error.message);
    case 'ProtocolError':
      return new ProtocolError(error.message);
    case 'StorageError':
      return new StorageError(error.message);
    case 'RpcError':
      if (typeof error.code === 'number') {
        return new RpcError(error.message, error.code);
      }
      break;
    case 'HttpError':
      if (typeof error.status === 'number') {
        return new HttpError(error.status);
      }
      break;
    case 'AbortError':
      return new DOMException(error.message, 'AbortError');
  }
  return new WorkerError(error.message);
}
