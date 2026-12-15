import {
  newPasswordSalt,
  passwordHash,
} from "#client/auth/password-hash.js";
import { rpc } from "#client/rpc/rpc.js";
import type { RpcOptions } from "#client/rpc/rpc.js";

export async function registerRequest(login: string, password: string) {
  const salt = newPasswordSalt();
  return { login, salt, hash: await passwordHash(password, salt) };
}

export async function loginRequest(
  login: string,
  password: string,
  options: RpcOptions,
) {
  const { salt } = await rpc("auth/salt", { login }, options);
  return { login, hash: await passwordHash(password, salt) };
}
