import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import ts from 'typescript';
import { build, type Rollup } from 'vite';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { pluginBuildHost } from './pluginBuildHost';

/** How long a test that builds may take: builds are slow on a busy machine. */
const BUILD_MS = 120_000;

/** Written out beside the host's own list: taking one away breaks every plugin that imports it. */
const SHARED = ['react', 'react/jsx-runtime', 'react-dom', '@tanstack/react-query', 'react-router-dom', '@byteshelf/plugin'];

describe('the modules plugins share with the app', () => {
  it('are those plugins are promised', () => {
    expect(pluginBuildHost.shared.map(({ name }) => name)).toEqual(SHARED);
  });

  it('each have their types in what a plugin\'s tsconfig extends', () => {
    const { config } = ts.readConfigFile(resolve('../plugins/tsconfig.base.json'), (path) => readFileSync(path, 'utf8')) as { config: { compilerOptions: { paths: Record<string, string[]> } } };
    const patterns = Object.keys(config.compilerOptions.paths).map((pattern) => new RegExp(`^${pattern.replace('*', '.+')}$`));

    expect(pluginBuildHost.shared.map(({ name }) => name).filter((name) => !patterns.some((pattern) => pattern.test(name)))).toEqual([]);
  });

  it('each export what they do elsewhere, where the app\'s import map says', async () => {
    // As a release is: Vitest's own is `test`.
    vi.stubEnv('NODE_ENV', 'production');
    const { output } = await build({ configFile: resolve('vite.config.ts'), logLevel: 'silent', build: { write: false } }).finally(() => vi.unstubAllEnvs()) as Rollup.RollupOutput;

    const page = String((output.find((each) => each.fileName === 'index.html') as Rollup.OutputAsset).source);
    const { imports } = JSON.parse(/<script type="importmap">([^<]+)<\/script>/.exec(page)![1]) as { imports: Record<string, string> };
    const exported = Object.entries(imports).map(([name, address]) => [name, (output.find((each) => `/${each.fileName}` === address) as Rollup.OutputChunk).exports]);

    expect(Object.fromEntries(exported)).toEqual({
      'react': expect.arrayContaining(['default', 'useState', 'createContext', 'lazy']),
      'react/jsx-runtime': expect.arrayContaining(['jsx', 'jsxs', 'Fragment']),
      'react-dom': expect.arrayContaining(['default', 'createPortal', 'flushSync']),
      '@tanstack/react-query': expect.arrayContaining(['useQuery', 'useQueryClient', 'QueryClient']),
      'react-router-dom': expect.arrayContaining(['useNavigate', 'Link']),
      '@byteshelf/plugin': expect.arrayContaining(['definePlugin', 'Card']),
    });
  }, BUILD_MS);
});

describe('a plugin built against the app', () => {
  // In the client, so that a plugin's own packages are found where the client's are.
  let home = '';
  let folder = '';

  beforeEach(() => {
    mkdirSync(resolve('test-results'), { recursive: true });
    home = mkdtempSync(resolve('test-results/build-'));
    folder = join(home, 'probe');
    write({
      'plugin.json': '{ "id": "probe", "name": "Probe", "api": 1 }',
      'tsconfig.json': `{ "extends": "${resolve('../plugins/tsconfig.base.json')}", "include": ["src"], "exclude": [] }`,
      'src/plugin.css': '@tailwind components; @tailwind utilities;',
      'src/plugin.tsx': `
        import { useState } from 'react';
        import { createPortal } from 'react-dom';
        import { useQuery } from '@tanstack/react-query';
        import { useNavigate } from 'react-router-dom';
        import { Card, definePlugin } from '@byteshelf/plugin';
        import './plugin.css';
        export const used = [useState, createPortal, useQuery, useNavigate];
        export default definePlugin({ viewers: [{ id: 'probe', mediaTypes: ['text/plain'], extensions: [], component: ({ file }) => <Card className="probe-bg-surface">{file.name}</Card> }] });`,
    });
  });

  afterEach(() => rmSync(home, { recursive: true, force: true }));

  function write(files: Record<string, string>): void {
    for (const [path, contents] of Object.entries(files)) {
      mkdirSync(dirname(join(folder, path)), { recursive: true });
      writeFileSync(join(folder, path), contents);
    }
  }

  /** Builds it as its own `npm run build` does, which knows nothing of Vitest's NODE_ENV. */
  function buildPlugin() {
    return spawnSync(process.execPath, [resolve('build/buildPlugin.ts')], { cwd: folder, encoding: 'utf8', env: { ...process.env, NODE_ENV: undefined } });
  }

  it('has the server\'s version, the app\'s colours, and every module the app shares left to it', () => {
    const { status, stderr, stdout } = buildPlugin();
    expect(status, stdout + stderr).toBe(0);

    const version = /<Version>(.+)<\/Version>/.exec(readFileSync(resolve('../ByteShelf.Server/ByteShelf.Server.csproj'), 'utf8'))![1];
    expect(JSON.parse(readFileSync(join(folder, 'dist/plugin.json'), 'utf8'))).toEqual({ id: 'probe', name: 'Probe', api: 1, version });

    const module = readFileSync(join(folder, 'dist/ui/plugin.js'), 'utf8');
    for (const shared of SHARED) expect(module).toContain(`from"${shared}"`);
    expect(readFileSync(join(folder, 'dist/ui/plugin.css'), 'utf8')).toContain('.probe-bg-surface{');
  }, BUILD_MS);

  it.each([
    ['a wrong type', 'export const wrong: number = \'text\';', 'src/Other.tsx(1,14): error TS2322'],
    ['react-router, a second copy of what react-router-dom passes on', 'import { useNavigate } from \'react-router\'; export const other = useNavigate;', /react-router, which .* is not among the modules the app shares/],
    ['a utility of the app\'s Tailwind config', 'export const other = <b className="bg-surface" />;', 'Utilities without the plugin\'s class prefix: bg-surface ('],
    ['a utility of the app\'s typography', 'export const other = <b className="text-body-md" />;', 'Utilities without the plugin\'s class prefix: text-body-md ('],
  ])('fails on %s', (_, source, reason) => {
    write({
      'src/Other.tsx': source,
      'src/plugin.tsx': 'import { definePlugin } from \'@byteshelf/plugin\'; export * from \'./Other\'; export default definePlugin({});',
    });

    const { status, stderr, stdout } = buildPlugin();
    expect(status, stdout).toBe(1);
    expect(stdout + stderr).toMatch(reason);
  }, BUILD_MS);

  it('is refused with the reason alone when its id reads as a server\'s zip', () => {
    folder = join(home, 'linux-x64');
    write({ 'plugin.json': '{ "id": "linux-x64", "name": "Probe", "api": 1 }' });

    const { status, stderr } = buildPlugin();
    expect([status, stderr]).toEqual([1, 'The plugin linux-x64 would be released under a name that reads as a server\'s zip.\n']);
  }, BUILD_MS);
});

describe('a plugin released beside the server', () => {
  it.each(['linux-x64', 'images-linux-arm64', 'win', 'images-linux', 'linux-x64-fonts'])('is refused as %s, which reads as a server\'s zip', (id) => {
    expect(() => pluginBuildHost.checks!({ id, version: '1.0.0' })).toThrow(`The plugin ${id} would be released under a name that reads as a server's zip.`);
  });

  it.each(['windows', 'linuxfonts'])('may be called %s', (id) => {
    expect(pluginBuildHost.checks!({ id, version: '1.0.0' })).toEqual([]);
  });
});
