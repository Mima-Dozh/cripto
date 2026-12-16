import assert from 'node:assert/strict';
import {spawnSync} from 'node:child_process';
import {mkdtemp, rm, writeFile} from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';

await test('Network config: custom file, environment priority and invalid ports', async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), 'course26-config-'));
  try {
    const file = path.join(directory, 'network.env');
    await writeFile(file, 'HOST=config.example\nPORT=18081\n');
    const moduleUrl = import.meta.resolve('#client-tools/network-config.ts');
    const script = `
      import {networkUrl} from ${JSON.stringify(moduleUrl)};
      console.log(networkUrl('HOST', 'PORT'));
    `;
    const run = (port?: string) => {
      const env: NodeJS.ProcessEnv = {...process.env, COURSE26_CONFIG: file};
      delete env.HOST;
      delete env.PORT;
      if (port !== undefined) {
        env.PORT = port;
      }
      return spawnSync(
        process.execPath,
        ['--input-type=module', '-e', script],
        {
          env,
          encoding: 'utf8',
        },
      );
    };
    const configured = run();
    assert.equal(configured.status, 0, configured.stderr);
    assert.equal(configured.stdout.trim(), 'http://config.example:18081');
    const overridden = run('18082');
    assert.equal(overridden.status, 0, overridden.stderr);
    assert.equal(overridden.stdout.trim(), 'http://config.example:18082');
    const invalid = run('70000');
    assert.notEqual(invalid.status, 0);
    assert.match(invalid.stderr, /Invalid port setting: PORT/);
  } finally {
    await rm(directory, {recursive: true, force: true});
  }
});
