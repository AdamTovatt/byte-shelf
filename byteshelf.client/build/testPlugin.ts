// Runs the tests of the plugin in the working directory: `node ../../byteshelf.client/build/testPlugin.ts`.
import { testPlugin } from '@easyreasy/plugin-build';
import { pluginHost } from './pluginHost.ts';

await testPlugin(pluginHost, process.cwd(), {
  filters: process.argv.slice(2),
  modules: { '@byteshelf/plugin/testing': 'src/plugin/testing.ts' },
});
