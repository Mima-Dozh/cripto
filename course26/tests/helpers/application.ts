import { networkPort, networkValue } from "#project/client/network-config.ts";
import type { ChildProcess } from "node:child_process";
import type { AddressInfo } from "node:net";
import { execFile, spawn, spawnSync } from "node:child_process";
import { once } from "node:events";
import { promisify } from "node:util";
import net from "node:net";
import { DatabaseSync } from "node:sqlite";
import path from "node:path";
async function freePort() {
  const s = net.createServer();
  s.listen(0, "127.0.0.1");
  await once(s, "listening");
  const port = (s.address() as AddressInfo).port;
  await new Promise<void>((resolve, reject) =>
    s.close((error) => (error ? reject(error) : resolve())),
  );
  return port;
}
export async function createApplication({ dataDir }: { dataDir: string }) {
  const [port, backendPort, grpcPort, producerPort, consumerPort] =
    await Promise.all([
      freePort(),
      freePort(),
      freePort(),
      freePort(),
      freePort(),
    ]);
  const rabbitUri =
    process.env.RABBITMQ_URI ||
    `amqp://${networkValue("RABBITMQ_HOST")}:${networkPort("RABBITMQ_PORT")}`;
  const children: ChildProcess[] = [];
  let logs = "";
  let db: DatabaseSync | undefined;
  const start = (cmd: string, args: string[], env: NodeJS.ProcessEnv = {}) => {
    const p = spawn(cmd, args, {
      env: { ...process.env, ...env },
      stdio: ["ignore", "pipe", "pipe"],
    });
    children.push(p);
    p.stdout.on("data", (b) => (logs += b));
    p.stderr.on("data", (b) => (logs += b));
    p.on("error", (e) => (logs += e.message));
    return p;
  };
  async function close() {
    db?.close();
    for (const child of children.reverse()) {
      if (child.exitCode === null && child.signalCode === null) {
        const done = once(child, "exit");
        child.kill("SIGTERM");
        await done;
      }
    }
  }
  try {
    if (process.env.TEST_DH_DATABASE) {
      const source = new DatabaseSync(process.env.TEST_DH_DATABASE, {
        readOnly: true,
      });
      let parameters;
      try {
        parameters = source
          .prepare(
            "SELECT modulus_hex, generator_hex FROM dh_parameters WHERE id=1",
          )
          .get();
      } finally {
        source.close();
      }
      if (
        typeof parameters?.modulus_hex !== "string" ||
        typeof parameters?.generator_hex !== "string"
      ) {
        throw Error("Source database has no DH parameters");
      }
      const migration = spawnSync(
        process.env.DOTNET_BIN || "dotnet",
        ["server/gRPC/bin/Release/net10.0/Course26.Server.dll", "--migrate"],
        { env: { ...process.env, DATA_DIR: dataDir }, encoding: "utf8" },
      );
      if (migration.error) throw migration.error;
      if (migration.status !== 0)
        throw Error(migration.stderr || migration.stdout);
      const destination = new DatabaseSync(path.join(dataDir, "server.sqlite"));
      try {
        destination
          .prepare(
            "INSERT INTO dh_parameters(id,modulus_hex,generator_hex) VALUES(1,?,?) ON CONFLICT(id) DO NOTHING",
          )
          .run(parameters.modulus_hex, parameters.generator_hex);
      } finally {
        destination.close();
      }
    }
    for (const [role, workerPort] of [
      ["producer", producerPort],
      ["consumer", consumerPort],
    ] as const) {
      const worker = start(
        process.env.DOTNET_BIN || "dotnet",
        [
          "server/BrokerWorker/bin/Release/net10.0/Course26.BrokerWorker.dll",
          role,
        ],
        {
          RABBITMQ_URI: rabbitUri,
          BROKER_WORKER_URL: "http://127.0.0.1:" + workerPort,
        },
      );
      for (let i = 0; ; i++) {
        try {
          await promisify(execFile)(process.env.DOTNET_BIN || "dotnet", [
            "server/Tests/bin/Release/net10.0/GrpcSmoke.dll",
            "--broker-check", "http://127.0.0.1:" + workerPort,
          ]);
          break;
        } catch {}
        if (i > 600 || worker.exitCode !== null) throw Error(logs);
        await new Promise((r) => setTimeout(r, 50));
      }
    }
    const launchServer = () =>
      start(
        process.env.DOTNET_BIN || "dotnet",
        ["server/gRPC/bin/Release/net10.0/Course26.Server.dll"],
        {
          DATA_DIR: dataDir,
          HOST: "127.0.0.1",
          PORT: String(backendPort),
          GRPC_HOST: "127.0.0.1",
          GRPC_PORT: String(grpcPort),
          BROKER_PRODUCER_URL: "http://127.0.0.1:" + producerPort,
          BROKER_CONSUMER_URL: "http://127.0.0.1:" + consumerPort,
          REDIS_CONNECTION:
            process.env.REDIS_CONNECTION ||
            `${networkValue("REDIS_HOST")}:${networkPort("REDIS_PORT")}`,
          REDIS_KEY_PREFIX:
            "course26:test:" + dataDir.split("/").at(-1) + ":session:",
        },
      );
    let proc = launchServer();
    async function ready() {
      for (let i = 0; ; i++) {
        try {
          if ((await fetch("http://127.0.0.1:" + backendPort + "/healthz")).ok)
            break;
        } catch {}
        if (i > 12000 || proc.exitCode !== null) throw Error(logs);
        await new Promise((r) => setTimeout(r, 50));
      }
    }
    await ready();
    async function restart() {
      const exited = once(proc, "exit");
      proc.kill("SIGKILL");
      await exited;
      proc = launchServer();
      await ready();
    }
    const frontend = start(process.execPath, ["client/dev-server.ts"], {
      CLIENT_HOST: "127.0.0.1",
      CLIENT_PORT: String(port),
      BACKEND_URL: "http://127.0.0.1:" + backendPort,
    });
    for (let i = 0; ; i++) {
      try {
        if ((await fetch("http://127.0.0.1:" + port)).ok) break;
      } catch {}
      if (i > 600 || frontend.exitCode !== null) throw Error(logs);
      await new Promise((r) => setTimeout(r, 50));
    }
    db = new DatabaseSync(dataDir + "/server.sqlite");
    return {
      port,
      backendPort,
      grpcPort,
      db,
      close,
      restart,
      logs: () => logs,
    };
  } catch (e) {
    await close();
    throw e;
  }
}
