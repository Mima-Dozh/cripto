import {readFileSync} from 'node:fs';
import {parseEnv} from 'node:util';
import path from 'node:path';

const defaults = parseEnv(
  readFileSync(
    process.env.COURSE26_CONFIG ||
      path.join(path.dirname(import.meta.dirname), '.env'),
    'utf8',
  ),
);

export function networkValue(name: string): string {
  const value = process.env[name] ?? defaults[name];
  if (!value?.trim()) {
    throw new Error(`Missing network setting: ${name}`);
  }
  return value;
}

export function networkPort(name: string): number {
  const port = Number(networkValue(name));
  if (!Number.isInteger(port) || port < 1 || port > 65535) {
    throw new Error(`Invalid port setting: ${name}`);
  }
  return port;
}

export function networkUrl(host: string, port: string): string {
  const hostname = networkValue(host);
  const authority = hostname.includes(':') ? `[${hostname}]` : hostname;
  return new URL(`http://${authority}:${networkPort(port)}`).origin;
}
