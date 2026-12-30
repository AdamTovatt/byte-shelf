// Runs the tests of the plugin in the working directory: `node ../../byteshelf.client/build/testPlugin.ts`.
import { testPlugin } from '@easyreasy/plugin-build';
import { pluginBuildHost } from './pluginBuildHost.ts';

await testPlugin(pluginBuildHost, process.cwd(), {
  filters: process.argv.slice(2),
  modules: { '@byteshelf/plugin/testing': 'src/plugin/testing.ts' },
});
