import {
  sealBlocks,
  openBlocks,
  verifyBlock,
} from '#client/crypto/message-blocks.js';
import test from 'node:test';
import assert from 'node:assert/strict';
import {mkdtemp, rm} from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import {createApplication} from './helpers/application.ts';
import {registerRequest, loginRequest} from './helpers/auth.ts';
import {rpc, RpcError} from '#client/rpc/rpc.js';
import {newKey, derive} from '#client/crypto/diffie-hellman.js';
import {sendMessageRequest} from '#client/messages/message-request.js';
import {BlockSendQueue} from '#client/messages/block-send-queue.js';
import {keyContext} from '#client/key-exchange/key-context.js';
import {hex, random, utf8} from '#client/crypto/bytes.js';
import type {
  Route,
  RpcRequests,
  CipherConfig,
  EncryptedMessageFragment,
} from '#client/shared/types.js';

test('Direct chats: reject groups, preserve two-person encryption and reject a third member', async () => {
  const dir = await mkdtemp(path.join(os.tmpdir(), 'course26-direct-'));
  let app: Awaited<ReturnType<typeof createApplication>> | undefined;
  try {
    app = await createApplication({dataDir: dir});
    const base = 'http://127.0.0.1:' + app.port;
    const tokens = new Map<string, string>();
    const users = ['alice', 'bobby', 'carol'];
    const call = <K extends Route>(
      user: string,
      route: K,
      body: RpcRequests[K],
    ) => rpc(route, body, {base, token: tokens.get(user)});
    // Send legacy wire fields deliberately, bypassing the new typed UI contract.
    const create = (body: object) =>
      call('alice', 'room/create', body as RpcRequests['room/create']);
    const reject = (promise: Promise<unknown>, code: number) =>
      assert.rejects(
        promise,
        (e: unknown) => e instanceof RpcError && e.code === code,
      );
    for (const login of users) {
      await rpc(
        'register',
        await registerRequest(login, 'Direct-password-26'),
        {base},
      );
      const auth = await rpc(
        'login',
        await loginRequest(login, 'Direct-password-26', {base}),
        {base},
      );
      tokens.set(login, auth.token);
    }
    const config: CipherConfig = {
      algorithm: 'Twofish',
      mode: 'CBC',
      padding: 'PKCS7',
    };
    await reject(create({...config, peer: 'bobby'}), 7);
    for (const peer of users.slice(1)) {
      await call('alice', 'contact/request', {login: peer});
      await call(peer, 'contact/answer', {login: 'alice', accept: true});
    }
    for (const peers of [
      [],
      ['bobby', 'carol'],
      ['bobby', 'bobby'],
      ['alice'],
      Array(64).fill('bobby'),
    ]) {
      await reject(create({...config, peers}), 3);
    }
    await reject(create({...config, peer: 'alice'}), 3);
    await reject(create({...config, peer: 'bobby', peers: ['carol']}), 3);
    await reject(
      create({...config, peer: 'bobby', peers: ['bobby', 'carol']}),
      3,
    );
    assert.equal((await call('alice', 'state', {})).rooms.length, 0);
    assert.equal(app.db.prepare('SELECT count(*) AS n FROM rooms').get()!.n, 0);

    const room = (await create({...config, peer: 'bobby'})).id;
    const legacy = (await create({...config, peers: ['bobby']})).id;
    await call('alice', 'room/close', {room: legacy});
    const state = (await call('alice', 'state', {})).rooms.find(
      r => r.id === room,
    )!;
    assert.deepEqual(
      state.members?.map(m => m.login),
      ['alice', 'bobby'],
    );
    assert.equal((await call('carol', 'state', {})).rooms.length, 0);
    const parameters = {
      modulusHex: state.dhModulus,
      generatorHex: state.dhGenerator,
    };
    const alice = newKey(parameters),
      bob = newKey(parameters);
    await reject(
      call('carol', 'key/publish', {room, publicKey: alice.publicKey}),
      5,
    );
    await call('alice', 'key/publish', {room, publicKey: alice.publicKey});
    await call('bobby', 'key/publish', {room, publicKey: bob.publicKey});
    assert.equal(
      keyContext(state),
      JSON.stringify([room, 'alice', 'bobby', 'Twofish', 'CBC', 'PKCS7']),
    );
    const key = await derive(
      alice.privateKey,
      bob.publicKey,
      keyContext(state),
      parameters,
    );
    const bobKey = await derive(
      bob.privateKey,
      alice.publicKey,
      keyContext(state),
      parameters,
    );
    assert.deepEqual(key, bobKey);
    const data = utf8('Личный чат');
    const meta = {
      type: 'text' as const,
      name: '',
      mime: 'text/plain',
      size: data.length,
    };
    // Each 16-byte ciphertext block travels through protobuf, SQLite and real RabbitMQ.
    const blockAddress = {
      room,
      sender: 'alice',
      recipient: 'bobby',
      id: hex(random(16)),
      part: 0,
      parts: 1,
    };
    let blockCount = 0;
    const accepted: number[] = [];
    let releaseFirst!: () => void;
    const first = new Promise<void>(resolve => {
      releaseFirst = resolve;
    });
    const controller = new AbortController();
    const outgoing = new BlockSendQueue(async block => {
      // Force part 1 to reach the real API before part 0.
      if (block.part === 0) {
        await first;
      }
      controller.signal.throwIfAborted();
      try {
        await call(
          'alice',
          'room/send',
          sendMessageRequest(block, config.mode),
        );
        accepted.push(block.part);
      } finally {
        if (block.part === 1) {
          releaseFirst();
        }
      }
    }, controller);
    for await (const block of sealBlocks(
      data,
      meta,
      key,
      config,
      blockAddress,
    )) {
      assert.equal(block.part, blockCount++);
      assert.equal(block.cipher.length, 32);
      await outgoing.enqueue(block);
    }
    await outgoing.drain();
    assert.equal(accepted.length, blockCount);
    assert.notEqual(accepted[0], 0);
    const received = new Map<number, EncryptedMessageFragment>();
    const blocksDeadline = Date.now() + 20000;
    while (received.size < blockCount && Date.now() < blocksDeadline) {
      const packet = await call('bobby', 'room/receive', {room});
      if (!packet.message) {
        continue;
      }
      assert.equal(packet.message.v, 3);
      assert.equal(packet.message.cipher.length, 32);
      await verifyBlock(packet.message, bobKey, config, blockAddress);
      received.set(packet.message.part, packet.message);
      await call('bobby', 'room/ack', {room, receipt: packet.receipt});
    }
    assert.equal(received.size, blockCount);
    assert.deepEqual(
      (await openBlocks([...received.values()], bobKey, config, blockAddress))
        .data,
      data,
    );
    assert.equal(
      (
        await call('alice', 'room/message-status', {
          room,
          messageId: blockAddress.id,
        })
      ).status,
      'delivered',
    );
    // Both directions use independent recipient queues, including identical message IDs.
    // Alice drains her view first; her ACKs must not consume bobby's waiting blocks.
    const sharedId = hex(random(16));
    const exchanges = await Promise.all(
      ['alice', 'bobby'].map(async sender => {
        const recipient = sender === 'alice' ? 'bobby' : 'alice';
        const plain = utf8('Message from ' + sender);
        const address = {
          room,
          sender,
          recipient,
          id: sharedId,
          part: 0,
          parts: 1,
        };
        const blocks: EncryptedMessageFragment[] = [];
        for await (const block of sealBlocks(
          plain,
          {...meta, size: plain.length},
          key,
          config,
          address,
        )) {
          blocks.push(block);
        }
        return {plain, address, blocks};
      }),
    );
    for (
      let part = 0;
      part < Math.max(...exchanges.map(e => e.blocks.length));
      part++
    ) {
      for (const exchange of exchanges) {
        if (exchange.blocks[part]) {
          await call(
            exchange.address.sender,
            'room/send',
            sendMessageRequest(exchange.blocks[part], config.mode),
          );
        }
      }
    }
    for (const exchange of [...exchanges].reverse()) {
      const blocks = new Map<number, EncryptedMessageFragment>();
      const deadline = Date.now() + 20000;
      while (blocks.size < exchange.blocks.length && Date.now() < deadline) {
        const packet = await call(exchange.address.recipient, 'room/receive', {
          room,
        });
        if (!packet.message) continue;
        assert.equal(packet.message.id, sharedId);
        assert.equal(packet.message.recipient, exchange.address.recipient);
        await verifyBlock(packet.message, key, config, exchange.address);
        blocks.set(packet.message.part, packet.message);
        await call(exchange.address.recipient, 'room/ack', {
          room,
          receipt: packet.receipt,
        });
      }
      assert.equal(blocks.size, exchange.blocks.length);
      assert.deepEqual(
        (await openBlocks([...blocks.values()], key, config, exchange.address))
          .data,
        exchange.plain,
      );
      assert.equal(
        (
          await call(exchange.address.sender, 'room/message-status', {
            room,
            messageId: sharedId,
          })
        ).status,
        'delivered',
      );
    }
    await app.restart();
    const restored = (await call('alice', 'state', {})).rooms.find(
      r => r.id === room,
    )!;
    assert.equal(keyContext(restored), keyContext(state));
    assert.equal(restored.publicA, alice.publicKey);
    assert.equal(restored.publicB, bob.publicKey);
    await call('alice', 'key/publish', {room, publicKey: alice.publicKey});
    await call('bobby', 'key/publish', {room, publicKey: bob.publicKey});

    assert.throws(
      () =>
        app!.db
          .prepare(
            'INSERT INTO room_members(room,login,position) VALUES(?,?,?)',
          )
          .run(room, 'carol', 2),
      /CHECK constraint failed/,
    );
    assert.equal(
      app.db
        .prepare('SELECT count(*) AS n FROM room_members WHERE room=?')
        .get(room)!.n,
      2,
    );
    await call('alice', 'contact/remove', {login: 'bobby'});
    assert.equal((await call('alice', 'state', {})).rooms.length, 0);
  } finally {
    if (app) {
      // Closing via API is exercised above; the integration harness owns only test processes/data.
      await app.close();
    }
    await rm(dir, {recursive: true, force: true});
  }
});
