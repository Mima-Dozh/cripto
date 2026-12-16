import {execFileSync} from 'node:child_process';
import {
  cpSync,
  readFileSync,
  readdirSync,
  rmSync,
  writeFileSync,
} from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {build} from 'esbuild';
const root = path.dirname(fileURLToPath(import.meta.url));
execFileSync(
  process.execPath,
  [path.join(root, 'generation/generate-protocol.ts')],
  {
    stdio: 'inherit',
  },
);
const tsc = path.join(root, 'node_modules/typescript/bin/tsc');
execFileSync(process.execPath, [tsc, '-p', 'tsconfig.tools.json'], {
  cwd: root,
  stdio: 'inherit',
});
// Assemble the page before replacing dist, so missing views fail the build early.
const publicDirectory = path.join(root, 'public');
const indexTemplate = path.join(publicDirectory, 'index.html');
const viewsDirectory = path.join(publicDirectory, 'views');
const index = readFileSync(indexTemplate, 'utf8').replace(
  /^([ \t]*)<!-- include: (views\/[a-z-]+\.html) -->$/gm,
  (_marker: string, indent: string, filename: string) =>
    readFileSync(path.join(publicDirectory, filename), 'utf8')
      .trimEnd()
      .split('\n')
      .map(line => indent + line)
      .join('\n'),
);
if (index.includes('<!-- include:')) {
  throw new Error('Unresolved HTML include in public/index.html');
}

const dist = path.join(root, 'dist');
const src = path.join(root, 'src');
rmSync(dist, {recursive: true, force: true});
execFileSync(
  process.execPath,
  [tsc, '-p', 'tsconfig.json', '--emitDeclarationOnly'],
  {
    cwd: root,
    stdio: 'inherit',
  },
);
// Keep module entry points for workers and Node tests; shared chunks preserve
// class identity across imports. esbuild resolves aliases and npm dependencies.
await build({
  entryPoints: readdirSync(src, {recursive: true, withFileTypes: true})
    .filter(entry => entry.isFile() && entry.name.endsWith('.ts'))
    .map(entry => path.join(entry.parentPath, entry.name)),
  outbase: src,
  outdir: dist,
  tsconfig: path.join(root, 'tsconfig.json'),
  bundle: true,
  splitting: true,
  format: 'esm',
  platform: 'browser',
  target: 'es2022',
});
cpSync(publicDirectory, path.join(root, 'dist'), {
  recursive: true,
  filter: source => source !== indexTemplate && source !== viewsDirectory,
});
writeFileSync(path.join(root, 'dist/index.html'), index);
cpSync(
  path.join(root, 'node_modules/@noble/hashes/LICENSE'),
  path.join(dist, 'noble-hashes.LICENSE'),
);
console.log('TypeScript client built: client/dist');
