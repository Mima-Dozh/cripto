import { rpcMethods } from "#client/rpc/rpc-methods.js";
import { frame, grpcStatus } from "#project/client/tests/protobuf.ts";
import type {
  Route,
  RpcRequests,
  RpcReplies,
  CipherConfig,
  FileMetadata,
  EncryptedMessageFragment,
} from "#client/shared/types.js";
import { rpc, RpcError } from "#client/rpc/rpc.js";
import { scryptSync } from "node:crypto";
import { DatabaseSync } from "node:sqlite";
import { spawnSync } from "node:child_process";
import test from "node:test";
import assert from "node:assert/strict";
import { mkdtemp, rm } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { createApplication } from "./helpers/application.ts";
import { registerRequest, loginRequest } from "./helpers/auth.ts";
import { passwordHash } from "#client/auth/password-hash.js";
import { sendMessageRequest } from "#client/messages/message-request.js";
import { newKey, derive } from "#client/crypto/diffie-hellman.js";
import { sealBlocks, openBlocks } from "#client/crypto/message-blocks.js";
import { random, hex, utf8, equal } from "#client/crypto/bytes.js";
test(
  "C# gRPC / gRPC-Web + real RabbitMQ + Redis: accounts, ACL, " +
    "contacts, DH, files, manual ACK, cancellation, disconnect " +
    "and API restart",
  async () => {
    const dir = await mkdtemp(path.join(os.tmpdir(), "course26-test-"));
    let app: Awaited<ReturnType<typeof createApplication>> | undefined;
    try {
      const migration = spawnSync(
        process.env.DOTNET_BIN || "dotnet",
        ["server/gRPC/bin/Release/net10.0/Course26.Server.dll", "--migrate"],
        { env: { ...process.env, DATA_DIR: dir }, encoding: "utf8" },
      );
      assert.equal(migration.status, 0, migration.stderr);
      const existing = new DatabaseSync(path.join(dir, "server.sqlite"));
      const salt = "00112233445566778899aabbccddeeff";
      existing
        .prepare("INSERT INTO users VALUES(?,?,?)")
        .run(
          "legacy_user",
          salt,
          scryptSync("Legacy-password-26", salt, 64).toString("hex"),
        );
      existing.close();
      app = await createApplication({ dataDir: dir });
      const base = "http://127.0.0.1:" + app.port;
      const tokens: Record<string, string> = {};
      assert.equal((await fetch(base + "/ui/app.js")).status, 200);
      assert.equal(
        (await fetch("http://127.0.0.1:" + app.backendPort + "/ui/app.js"))
          .status,
        404,
      );
      assert.equal(
        (await fetch("http://127.0.0.1:" + app.backendPort + "/healthz"))
          .status,
        200,
      );
      async function call<K extends Route>(
        route: K,
        body: object = {},
        user?: string | null,
        expected = 200,
      ): Promise<RpcReplies[K]> {
        const codes: Record<number, number> = {
          400: 3,
          401: 16,
          403: 7,
          404: 5,
          409: 9,
        };
        const code = codes[expected];
        try {
          const result = await rpc(route, body as RpcRequests[K], {
            base,
            token: user ? tokens[user] : undefined,
          });
          assert.ok(expected < 400, `Expected error ${expected} for ${route}`);
          return result;
        } catch (error) {
          if (expected < 400) {
            if (error instanceof Error)
              error.message = route + ": " + error.message;
            throw error;
          }
          assert.ok(error instanceof RpcError);
          assert.ok(
            error.code === code || (expected === 409 && error.code === 6),
            `${route}: expected ${code}, got ${error.code}: ${error.message}`,
          );
          // Error cases only assert status; no reply is consumed.
          return {} as RpcReplies[K];
        }
      }
      async function receiveMessage(room: string, user: string) {
        const deadline = Date.now() + 20000;
        do {
          try {
            const packet = await call("room/receive", { room }, user);
            if (packet.message) return packet;
          } catch (error) {
            if (!(error instanceof RpcError) || error.code !== 14) throw error;
          }
          await new Promise((resolve) => setTimeout(resolve, 100));
        } while (Date.now() < deadline);
        assert.fail("Message was not delivered before deadline");
      }
      const native = spawnSync(
        process.env.DOTNET_BIN || "dotnet",
        [
          "server/Tests/bin/Release/net10.0/GrpcSmoke.dll",
          "127.0.0.1:" + app.grpcPort,
        ],
        { encoding: "utf8" },
      );
      assert.equal(native.status, 0, native.stderr || native.error?.message);
      assert.equal(
        (await fetch(base + "/api/state", { method: "POST" })).status,
        404,
      );
      const malformed = await fetch(base + "/course26.Account/State", {
        method: "POST",
        headers: { "Content-Type": "application/grpc-web+proto" },
        body: new Uint8Array([0, 0, 0, 0, 99]),
      });
      // Invalid framing is rejected by the standard ASP.NET Core gRPC reader.
      assert.equal(await grpcStatus(malformed), 13);
      const foreign = await fetch(base + "/course26.Account/State", {
        method: "POST",
        headers: {
          "Content-Type": "application/grpc-web+proto",
          Origin: "https://evil.invalid",
        },
        body: frame(new Uint8Array()),
      });
      assert.equal(await grpcStatus(foreign), 7);
      assert.equal(
        (
          await call(
            "login",
            await loginRequest("legacy_user", "Legacy-password-26", { base }),
          )
        ).user,
        "legacy_user",
      );
      for (const login of ["alice", "bobby", "mallory"]) {
        await call(
          "register",
          await registerRequest(login, "Password-test-26"),
          null,
          201,
        );
        tokens[login] = (
          await call(
            "login",
            await loginRequest(login, "Password-test-26", { base }),
          )
        ).token;
      }
      await call(
        "register",
        await registerRequest("alice", "Password-test-26"),
        null,
        409,
      );
      await call(
        "login",
        await loginRequest("alice", "incorrect", { base }),
        null,
        401,
      );
      await call("state", {}, null, 401);
      const stored = app.db
        .prepare("SELECT * FROM users WHERE login=?")
        .get("alice");
      assert.ok(
        stored &&
          typeof stored.salt === "string" &&
          typeof stored.password === "string",
      );
      assert.notEqual(stored.password, "Password-test-26");
      assert.equal(stored.salt.length, 32);
      assert.equal(
        stored.password,
        scryptSync("Password-test-26", stored.salt, 64).toString("hex"),
      );
      await assert.rejects(
        rpc("state", {}, { base, signal: AbortSignal.abort() }),
        { name: "AbortError" },
      );
      const config: CipherConfig = {
        algorithm: "Twofish",
        mode: "CBC",
        padding: "PKCS7",
      };
      await call("room/create", { peer: "bobby", ...config }, "alice", 403);
      await call("contact/request", { login: "bobby" }, "alice", 201);
      await call(
        "contact/answer",
        { login: "bobby", accept: true },
        "alice",
        404,
      );
      await call("contact/answer", { login: "alice" }, "bobby", 400);
      await call("contact/answer", { login: "alice", accept: true }, "bobby");
      for (const padding of ["Zeros", "ANSI_X923", "PKCS7", "ISO10126"]) {
        const room = (
          await call(
            "room/create",
            { peer: "bobby", ...config, padding },
            "alice",
            201,
          )
        ).id;
        await call("room/close", { room }, "alice");
      }
      await call("contact/request", { login: "mallory" }, "alice", 201);
      await call(
        "contact/answer",
        { login: "alice", accept: false },
        "mallory",
      );
      assert.equal((await call("state", {}, "alice")).contacts.length, 1);
      for (const algorithm of ["Twofish", "MAGENTA"] as const) {
        config.algorithm = algorithm;
        config.mode = algorithm === "MAGENTA" ? "RandomDelta" : "CBC";
        const room = (
          await call("room/create", { peer: "bobby", ...config }, "alice", 201)
        ).id;
        const roomState = (await call("state", {}, "alice")).rooms.find(
          (r) => r.id === room,
        )!;
        await call("key/parameters", { room }, "mallory", 404);
        await call("key/peer", { room }, "mallory", 404);
        const parameters = await call("key/parameters", { room }, "alice");
        assert.deepEqual(parameters, {
          modulusHex: roomState.dhModulus,
          generatorHex: roomState.dhGenerator,
        });
        assert.deepEqual(await call("key/peer", { room }, "alice"), {
          user: "bobby",
        });
        const a = newKey(parameters),
          b = newKey(parameters);
        await call(
          "key/publish",
          { room, publicKey: a.publicKey },
          "mallory",
          404,
        );
        await call(
          "key/publish",
          { room, publicKey: "00".repeat(256) },
          "alice",
          400,
        );
        await call("key/publish", { room, publicKey: a.publicKey }, "alice");
        await call("key/publish", { room, publicKey: b.publicKey }, "bobby");
        assert.deepEqual(await call("key/peer", { room }, "alice"), {
          user: "bobby",
          publicKey: b.publicKey,
        });
        await call(
          "key/publish",
          { room, publicKey: newKey(parameters).publicKey },
          "alice",
          409,
        );
        const context = JSON.stringify([
          room,
          "alice",
          "bobby",
          config.algorithm,
          config.mode,
          config.padding,
        ]);
        const ka = await derive(a.privateKey, b.publicKey, context, parameters),
          kb = await derive(b.privateKey, a.publicKey, context, parameters);
        assert.ok(equal(ka, kb));
        // Large-file cryptography is covered separately; this scenario exercises real delivery.
        const data = random(257);
        const meta: FileMetadata = {
          type: "file",
          name: "private.bin",
          mime: "application/octet-stream",
          size: data.length,
        };
        const id = hex(random(16));
        const blocks: EncryptedMessageFragment[] = [];
        for await (const block of sealBlocks(data, meta, ka, config, {
          room,
          sender: "alice",
          recipient: "bobby",
          id,
          part: 0,
          parts: 1,
        })) {
          blocks.push(block);
        }
        const parts = blocks.length;
        const received: EncryptedMessageFragment[] = [];
        await call("room/leave", { room }, "bobby");
        for (let part = 0; part < parts; part++) {
          const encryptedFragment = blocks[part];
          if (part === 0)
            await call(
              "room/send",
              {
                ...sendMessageRequest(encryptedFragment, config.mode),
                part: 0xffffffff,
              },
              "alice",
              400,
            );
          const request = sendMessageRequest(encryptedFragment, config.mode);
          if (part === 0) {
            await call(
              "room/send",
              { ...request, user: "bobby" },
              "alice",
              400,
            );
            await call("room/send", { ...request, iv: "" }, "alice", 400);
            await call(
              "room/send",
              {
                ...request,
                delta:
                  config.mode === "RandomDelta" ? undefined : "0".repeat(32),
              },
              "alice",
              400,
            );
          }
          const accepted = await call("room/send", request, "alice", 202);
          assert.equal(accepted.messageId, id);
          if (part === 0) {
            await call("room/send", request, "alice", 202);
            assert.equal(
              app.db
                .prepare(
                  "SELECT count(*) AS n FROM message_fragments WHERE message_id=?",
                )
                .get(id)!.n,
              1,
            );
          }
        }
        await call("room/receive", { room }, "bobby", 409);
        await call("key/publish", { room, publicKey: b.publicKey }, "bobby");
        for (let i = 0; i < parts; i++) {
          const packet = await receiveMessage(room, "bobby");
          assert.ok(packet.message);
          received.push(packet.message);
          await call(
            "room/ack",
            { room, receipt: packet.receipt },
            "alice",
            404,
          );
          await call("room/ack", { room, receipt: packet.receipt }, "bobby");
        }
        assert.deepEqual(
          (
            await openBlocks(received, kb, config, {
              room,
              sender: "alice",
              recipient: "bobby",
            })
          ).data,
          data,
        );
        assert.deepEqual(
          await call("room/message-status", { room, messageId: id }, "alice"),
          {
            messageId: id,
            status: "delivered",
            parts,
            acceptedParts: parts,
            sentParts: parts,
            deliveredParts: parts,
          },
        );
        assert.equal(
          app.db
            .prepare(
              "SELECT count(*) AS n FROM message_fragments WHERE message_id=? AND payload IS NOT NULL",
            )
            .get(id)!.n,
          0,
        );
        await call(
          "room/message-status",
          { room, messageId: id },
          "bobby",
          404,
        );
        assert.equal(
          (await call("room/receive", { room }, "bobby")).message,
          null,
        );
        if (config.algorithm === "MAGENTA") {
          const crashBlocks: EncryptedMessageFragment[] = [];
          for await (const block of sealBlocks(
            utf8("survives API crash"),
            { type: "text", name: "x", mime: "text/plain", size: 18 },
            ka,
            config,
            {
              room,
              sender: "alice",
              recipient: "bobby",
              id: hex(random(16)),
              part: 0,
              parts: 1,
            },
          )) {
            crashBlocks.push(block);
            await call(
              "room/send",
              sendMessageRequest(block, config.mode),
              "alice",
            );
          }
          const crashFragment = crashBlocks[0];
          const pending = await receiveMessage(room, "bobby");
          assert.equal(pending.message?.id, crashFragment.id);
          await app.restart();
          await call("key/publish", { room, publicKey: a.publicKey }, "alice");
          await call("key/publish", { room, publicKey: b.publicKey }, "bobby");
          await call("room/ack", { room, receipt: pending.receipt }, "bobby");
          await call("room/ack", { room, receipt: pending.receipt }, "bobby");
          for (let i = 1; i < crashBlocks.length; i++) {
            const packet = await receiveMessage(room, "bobby");
            assert.equal(packet.message?.id, crashFragment.id);
            await call("room/ack", { room, receipt: packet.receipt }, "bobby");
          }
          assert.equal(
            (
              await call(
                "room/message-status",
                { room, messageId: crashFragment.id },
                "alice",
              )
            ).status,
            "delivered",
          );
        }
        const cancelled = hex(random(16));
        const stream = sealBlocks(
          utf8("cancel me"),
          { type: "text", name: "x", mime: "text/plain", size: 9 },
          ka,
          config,
          {
            room,
            sender: "alice",
            recipient: "bobby",
            id: cancelled,
            part: 0,
            parts: 1,
          },
        );
        const item = await stream.next();
        assert.equal(item.done, false);
        const e = item.value as EncryptedMessageFragment;
        await call(
          "room/send",
          sendMessageRequest(e, config.mode),
          "alice",
          202,
        );
        await call("room/cancel", { room, id: cancelled }, "alice");
        assert.equal(
          (await call("room/receive", { room }, "bobby")).message,
          null,
        );
        await call(
          "room/send",
          sendMessageRequest(e, config.mode),
          "alice",
          409,
        );
        await call("room/leave", { room, both: true }, "bobby");
        await call(
          "room/send",
          sendMessageRequest(e, config.mode),
          "alice",
          409,
        );
        await call("room/close", { room }, "alice");
        await call(
          "key/publish",
          { room, publicKey: b.publicKey },
          "bobby",
          409,
        );
      }
      await call("contact/remove", { login: "bobby" }, "alice");
      assert.equal((await call("state", {}, "bobby")).contacts.length, 0);
      // Authentication belongs to Redis; restarting the API must keep the same bearer token valid.
      await app.restart();
      assert.equal((await call("state", {}, "alice")).user, "alice");
      await call("logout", {}, "alice");
      await call("state", {}, "alice", 401);
      // A browser stores the cookie across page/browser restarts, without exposing the token to JS.
      async function cookieCall(
        method: string,
        body = {},
        cookie = "",
        user = "",
        origin = base,
      ) {
        const route = (Object.keys(rpcMethods) as Route[]).find(
          (route) => rpcMethods[route].name === method,
        )!;
        let responseCookie = "";
        let reply: Record<string, unknown> = {};
        let code = 0;
        try {
          reply = (await rpc(route, body, {
            base,
            cookie: true,
            user,
            fetch: async (input, init) => {
              const headers = new Headers(init?.headers);
              headers.set("Origin", origin);
              headers.set("Cookie", cookie);
              const response = await fetch(input, { ...init, headers });
              responseCookie =
                response.headers
                  .getSetCookie()
                  .find((value) => /; path=\/(?:;|$)/i.test(value)) || "";
              return response;
            },
          })) as unknown as Record<string, unknown>;
        } catch (error) {
          if (!(error instanceof RpcError)) throw error;
          code = error.code;
        }
        return { reply, code, cookie: responseCookie };
      }

      const saltReply = await cookieCall("GetSalt", { login: "alice" });
      assert.equal(saltReply.reply.salt, stored.salt);
      assert.equal(saltReply.code, 0);
      const login = await cookieCall("Login", {
        login: "alice",
        hash: await passwordHash(
          "Password-test-26",
          String(saltReply.reply.salt),
        ),
      });
      assert.equal(login.reply.user, "alice");
      assert.ok(!login.reply.token);
      assert.match(login.cookie, /httponly/i);
      assert.match(login.cookie, /samesite=strict/i);
      assert.match(login.cookie, /max-age=43200/i);
      assert.match(login.cookie, /expires=/i);
      assert.match(login.cookie, /path=\/(?:;|$)/i);
      const cookie = login.cookie.split(";")[0];
      const stateCookie = await cookieCall("State", {}, cookie);
      assert.equal(stateCookie.reply.user, "alice");
      assert.equal(stateCookie.cookie, "", "State must not renew a fixed-lifetime cookie");
      assert.equal((await cookieCall("State")).code, 16);
      assert.equal((await cookieCall("Logout", {}, cookie, "bobby")).code, 16);
      assert.equal((await cookieCall("Logout", {}, cookie)).code, 16);
      assert.equal(
        (
          await cookieCall(
            "Logout",
            {},
            cookie,
            "alice",
            "https://evil.invalid",
          )
        ).code,
        7,
      );
      assert.equal((await cookieCall("State", {}, cookie, "", "")).code, 7);
      await app.restart();
      assert.equal((await cookieCall("State", {}, cookie)).reply.user, "alice");
      const logout = await cookieCall("Logout", {}, cookie, "alice");
      assert.equal(logout.code, 0);
      assert.match(logout.cookie, /expires=Thu, 01 Jan 1970/i);
      assert.equal((await cookieCall("State", {}, cookie)).code, 16);
    } catch (error) {
      console.error(app?.logs());
      throw error;
    } finally {
      await app?.close();
      await rm(dir, { recursive: true, force: true });
    }
  },
);
