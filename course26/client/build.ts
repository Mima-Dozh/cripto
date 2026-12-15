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
import ts from 'typescript';
const root = path.dirname(fileURLToPath(import.meta.url));
const tsc = path.join(root, 'node_modules/typescript/bin/tsc');
execFileSync(process.execPath, [tsc, '-p', 'tsconfig.tools.json'], {
  cwd: root,
  stdio: 'inherit',
});
execFileSync(process.execPath, [tsc, '-p', 'tsconfig.json', '--noEmit'], {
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

rmSync(path.join(root, 'dist'), {recursive: true, force: true});
execFileSync(process.execPath, [tsc, '-p', 'tsconfig.json'], {
  cwd: root,
  stdio: 'inherit',
});
// Node resolves #client through package.json. Browsers and workers need URLs.
// Rewrite string literals in emitted modules and declarations, leaving source intact.
const dist = path.join(root, 'dist');
for (const entry of readdirSync(dist, {recursive: true, withFileTypes: true})) {
  if (!entry.isFile() || !/\.(js|ts)$/.test(entry.name)) {
    continue;
  }
  const filename = path.join(entry.parentPath, entry.name);
  let code = readFileSync(filename, 'utf8');
  const source = ts.createSourceFile(
    filename,
    code,
    ts.ScriptTarget.ES2022,
    true,
  );
  const replacements: {start: number; end: number; value: string}[] = [];
  function visit(node: ts.Node) {
    if (ts.isStringLiteral(node) && node.text.startsWith('#client/')) {
      const target = path.join(dist, node.text.slice('#client/'.length));
      const relative = path
        .relative(path.dirname(filename), target)
        .split(path.sep)
        .join('/');
      replacements.push({
        start: node.getStart(source),
        end: node.getEnd(),
        value: JSON.stringify(
          relative.startsWith('.') ? relative : './' + relative,
        ),
      });
    }
    ts.forEachChild(node, visit);
  }
  visit(source);
  for (const replacement of replacements.reverse()) {
    code =
      code.slice(0, replacement.start) +
      replacement.value +
      code.slice(replacement.end);
  }
  writeFileSync(filename, code);
}
cpSync(publicDirectory, path.join(root, 'dist'), {
  recursive: true,
  filter: source => source !== indexTemplate && source !== viewsDirectory,
});
writeFileSync(path.join(root, 'dist/index.html'), index);
cpSync(
  path.join(root, 'node_modules/@noble/hashes'),
  path.join(root, 'dist/vendor/noble-hashes'),
  {
    recursive: true,
    filter: source =>
      path.extname(source) === '' ||
      source.endsWith('.js') ||
      source.endsWith('LICENSE'),
  },
);
console.log('TypeScript client built: client/dist');
