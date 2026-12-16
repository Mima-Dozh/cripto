import {execFileSync} from 'node:child_process';
import {readFileSync, readdirSync, writeFileSync} from 'node:fs';
import path from 'node:path';

const root = path.dirname(path.dirname(import.meta.dirname));
execFileSync(
  path.join(root, 'client/node_modules/.bin/buf'),
  ['generate', '--template', path.join(import.meta.dirname, 'buf.gen.yaml')],
  {
    cwd: root,
    env: {
      ...process.env,
      PATH: path.dirname(process.execPath) + path.delimiter + process.env.PATH,
    },
    stdio: 'inherit',
  },
);
// Keep generated imports consistent with the project's source aliases.
const source = path.join(root, 'client/src');
const generated = path.join(source, 'rpc/gen');
for (const entry of readdirSync(generated, {
  recursive: true,
  withFileTypes: true,
})) {
  if (!entry.isFile() || !entry.name.endsWith('.ts')) {
    continue;
  }
  const file = path.join(entry.parentPath, entry.name);
  const code = readFileSync(file, 'utf8').replace(
    /from "(\.[^"]+)"/g,
    (_match, specifier: string) => {
      const target = path.resolve(path.dirname(file), specifier);
      return (
        'from "#client/' +
        path.relative(source, target).split(path.sep).join('/') +
        '"'
      );
    },
  );
  writeFileSync(file, code);
}
