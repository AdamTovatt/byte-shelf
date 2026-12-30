import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { definePluginHost, PluginRefusedError } from '@easyreasy/plugin-build';
import { uiPreset } from '../src/ui/tailwind/preset.js';
import appStyles from '../tailwind.config.js';

/** This app as plugins are built against it: what they share with it, the styles they get, and what their builds refuse. */
export const pluginBuildHost = definePluginHost({
  name: 'byteshelf',
  root: resolve(import.meta.dirname, '..'),
  // Part of what a plugin's `api` promises: raise it when one goes. plugins/tsconfig.base.json gives each its types.
  shared: [
    { name: 'react', isCommonJs: true },
    { name: 'react/jsx-runtime', isCommonJs: true },
    { name: 'react-dom', isCommonJs: true },
    { name: '@tanstack/react-query' },
    { name: 'react-router-dom', passesOn: ['react-router'] },
    { name: '@byteshelf/plugin', source: 'src/plugin/index.ts' },
  ],
  preset: uiPreset,
  appStyles,
  // Utilities too: Tailwind leaves out those the app itself does not use.
  appStylesheets: [resolve(import.meta.dirname, '../src/ui/typography.css')],
  version: serverVersion(),
  checks: ({ id }) => {
    refuseServerZipName(id);
    return [];
  },
});

/** The server's version, which is that of the plugins made here. */
function serverVersion(): string {
  const project = readFileSync(resolve(import.meta.dirname, '../../ByteShelf.Server/ByteShelf.Server.csproj'), 'utf8');
  const version = /<Version>([^<]+)<\/Version>/.exec(project)?.[1];
  if (!version) throw new Error('ByteShelf.Server.csproj has no <Version>.');
  return version;
}

/**
 * Refuses an id the plugin cannot be released under, as byteshelf-<id>.zip: updaemon picks the one asset
 * ending in the machine's -<rid>.zip, so a plugin's that ends like a server's would stop every installed
 * server from updating.
 */
function refuseServerZipName(id: string): void {
  if (/-(linux|osx|win)(-[a-z0-9]+)*$/.test(`-${id}`)) throw new PluginRefusedError(`The plugin ${id} would be released under a name that reads as a server's zip.`);
}
