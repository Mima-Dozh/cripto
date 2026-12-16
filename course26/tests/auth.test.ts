import { frame, grpcStatus } from "#project/client/tests/protobuf.ts";
import test from "node:test";
import assert from "node:assert/strict";
import { mkdtemp, rm } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { createApplication } from "./helpers/application.ts";
import { registerRequest } from "./helpers/auth.ts";
import { rpc, RpcError } from "#client/rpc/rpc.js";
import { passwordHash } from "#client/auth/password-hash.js";
import type { RpcRequests } from "#client/shared/types.js";

test("Authentication: register login/hash/salt, fetch salt, then login with hash", async () => {
  const dir = await mkdtemp(path.join(os.tmpdir(), "course26-auth-"));
  let app: Awaited<ReturnType<typeof createApplication>> | undefined;
  try {
    app = await createApplication({ dataDir: dir });
    const options = { base: "http://127.0.0.1:" + app.port };
    const rejection = (request: Promise<unknown>, code: number) =>
      assert.rejects(
        request,
        (e: unknown) => e instanceof RpcError && e.code === code,
      );
    for (const endpoint of [
      "Chat/State",
      "Chat/ContactRequest",
      "Chat/RoomCreate",
      "Rooms/RoomSend",
      "Contacts/RoomReceive",
      "Chat/Register",
      "Auth/State",
      "Chat/PublishKey",
      "KeyExchange/RoomSend",
    ]) {
      const response = await fetch(options.base + "/course26." + endpoint, {
        method: "POST",
        headers: { "Content-Type": "application/grpc-web+proto" },
        body: frame(new Uint8Array()),
      });
      assert.equal(await grpcStatus(response), 12);
    }
    const credentials = await registerRequest("alice", "Секретный пароль 26");
    for (const invalid of [
      { ...credentials, hash: "" },
      { ...credentials, hash: "0".repeat(127) },
      { ...credentials, hash: "g".repeat(128) },
      { ...credentials, salt: "" },
      { ...credentials, salt: "ff" },
      { ...credentials, salt: "x".repeat(32) },
      { login: "alice", password: "Секретный пароль 26" },
    ]) {
      await rejection(
        rpc("register", invalid as RpcRequests["register"], options),
        3,
      );
    }
    assert.equal(app.db.prepare("SELECT count(*) AS n FROM users").get()!.n, 0);
    assert.deepEqual(await rpc("register", credentials, options), { ok: true });
    await rejection(rpc("register", credentials, options), 6);
    const stored = app.db
      .prepare("SELECT salt,password FROM users WHERE login=?")
      .get("alice");
    assert.equal(stored!.salt, credentials.salt);
    assert.equal(
      stored!.password,
      credentials.hash,
      "must store supplied hash without hashing again",
    );
    const { salt } = await rpc("auth/salt", { login: "alice" }, options);
    assert.equal(salt, credentials.salt);
    await rejection(rpc("auth/salt", { login: "missing_user" }, options), 5);
    await rejection(rpc("auth/salt", { login: "" }, options), 3);
    await rejection(
      rpc("login", { login: "alice", hash: "0".repeat(128) }, options),
      16,
    );
    await rejection(
      rpc(
        "login",
        {
          login: "alice",
          password: "Секретный пароль 26",
        } as unknown as RpcRequests["login"],
        options,
      ),
      3,
    );
    const hash = await passwordHash("Секретный пароль 26", salt);
    const login = await rpc("login", { login: "alice", hash }, options);
    assert.equal(login.user, "alice");
    assert.deepEqual(Object.keys(login).sort(), ["token", "user"]);
    assert.equal(
      (await rpc("state", {}, { ...options, token: login.token })).user,
      "alice",
    );
    await app.restart();
    assert.equal(
      (await rpc("auth/salt", { login: "alice" }, options)).salt,
      salt,
    );
    assert.equal(
      (await rpc("login", { login: "alice", hash }, options)).user,
      "alice",
    );
  } finally {
    await app?.close();
    await rm(dir, { recursive: true, force: true });
  }
});
