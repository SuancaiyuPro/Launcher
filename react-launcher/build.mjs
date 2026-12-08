import { build } from 'esbuild';
import { copyFile, mkdir, readFile, writeFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = dirname(fileURLToPath(import.meta.url));
const output = join(root, 'dist');
const require = createRequire(import.meta.url);
await mkdir(output, { recursive: true });
await build({
  absWorkingDir: root,
  entryPoints: { app: 'src/app.tsx' },
  outdir: output,
  format: 'esm',
  bundle: true,
  minify: true,
  target: 'chrome130',
  external: ['/coastal-night.png'],
});

const glass = dirname(require.resolve('@ttqtt/liquid-glass-react/package.json'));
const react = dirname(require.resolve('react/package.json'));
const reactDom = dirname(require.resolve('react-dom/package.json'));
const reactDomRequire = createRequire(join(reactDom, 'package.json'));
const scheduler = dirname(reactDomRequire.resolve('scheduler/package.json'));
const notices = [
  ['Liquid Glass React', glass, 'LICENSE'],
  ['Liquid Glass React third-party notices', glass, 'THIRD_PARTY_NOTICES.md'],
  ['React', react, 'LICENSE'],
  ['React DOM', reactDom, 'LICENSE'],
  ['React Scheduler', scheduler, 'LICENSE'],
];
const texts = await Promise.all(notices.map(async ([name, directory, filename]) =>
  name + '\r\n\r\n' + await readFile(join(directory, filename), 'utf8')));
await Promise.all([
  copyFile(join(root, 'index.html'), join(output, 'index.html')),
  copyFile(join(root, '..', 'launcher-art', 'coastal-night.png'), join(output, 'coastal-night.png')),
  writeFile(join(output, 'licenses.txt'), texts.join('\r\n\r\n')),
]);
