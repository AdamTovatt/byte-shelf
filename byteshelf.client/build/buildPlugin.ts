// Checks the types of the plugin in the working directory and builds it, with its server part if it has one: `node ../../byteshelf.client/build/buildPlugin.ts`.
import { buildPlugin } from '@easyreasy/plugin-build';
import { pluginBuildHost } from './pluginBuildHost.ts';

await buildPlugin(pluginBuildHost, process.cwd());
