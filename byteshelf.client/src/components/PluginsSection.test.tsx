// @vitest-environment happy-dom
import { act, type ReactNode } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { PluginsSection } from './PluginsSection';
import { usePlugins } from '../hooks/usePlugins';
import { PluginHost } from '../lib/plugins/pluginHost';
import { definePlugin } from '../lib/plugins/pluginDefinition';
import { saveTokens } from '../services/authService';
import { installFakeWebLocks } from '../test/fakeWebLocks';
import { inAnHour, json, stubServer } from '../test/fakeServer';
import { pluginView } from '../test/plugins';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// The app's one host, a new one for each test.
const page = vi.hoisted(() => ({ host: undefined as unknown }));
vi.mock('../lib/plugins/pluginHost', async (original) => ({
  ...await original<typeof import('../lib/plugins/pluginHost')>(),
  get pluginHost() {
    return page.host;
  },
}));

describe('the plugins in settings', () => {
  let root: Root;
  let sent: string[];
  let host: PluginHost;

  /** Shows the section, `beside` after it, on a server answering the plugins with `answer`. */
  async function show(answer: () => Response, beside?: ReactNode): Promise<void> {
    sent = stubServer(async () => answer());
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    await act(async () => root.render(<QueryClientProvider client={client}><PluginsSection />{beside}</QueryClientProvider>));
    await vi.waitFor(() => expect(client.isFetching()).toBe(0));
    expect(sent).toEqual(['GET /api/plugins Bearer t']);
  }

  function shows(text: string): Promise<void> {
    return vi.waitFor(() => expect(document.body.textContent).toContain(text));
  }

  beforeEach(() => {
    host = page.host = new PluginHost({
      importModule: async (url) => {
        if (url.includes('/broken/')) throw new Error('It threw.');
        return { default: definePlugin({}) };
      },
      loadStylesheet: () => ({ loaded: Promise.resolve(), remove: () => undefined }),
    });
    localStorage.clear();
    installFakeWebLocks();
    saveTokens({ token: 't', expiresAt: inAnHour(), refreshToken: 'r' });
    root = createRoot(document.body.appendChild(document.createElement('div')));
  });

  afterEach(() => {
    act(() => root.unmount());
    document.body.innerHTML = '';
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('is not there on a server without plugins', async () => {
    // Drawn from the same answer, so once it is, so is the section.
    function Answered() {
      return usePlugins().data && <p>Answered</p>;
    }
    await show(() => json({ plugins: [], skipped: [] }), <Answered />);

    await shows('Answered');
    expect(document.body.textContent).toBe('Answered');
  });

  it('lists each plugin with its version, and each skipped one with the reason', async () => {
    await show(() => json({
      plugins: [pluginView('markdown', { name: 'Markdown', version: '2.4.0', moduleUrl: null })],
      skipped: [
        { folder: '/plugins/images', id: 'images', name: 'Images', version: '3.0.0', reason: 'It is for plugin api 2.' },
        { folder: '/plugins/nameless', id: 'nameless', name: null, version: null, reason: 'It has no name.' },
        { folder: '/plugins/nothing', id: null, name: null, version: null, reason: 'It has no plugin.json.' },
      ],
    }));

    await shows('Markdown');
    await shows('Version 2.4.0');
    await shows('Images');
    await shows('Version 3.0.0 · /plugins/images');
    await shows('Skipped: It is for plugin api 2.');
    await shows('nameless/plugins/namelessSkipped: It has no name.');
    await shows('Unknown plugin/plugins/nothingSkipped: It has no plugin.json.');
  });

  it('says why a plugin\'s part in the web UI failed, beside that plugin alone', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const plugins = ['broken', 'healthy'].map((id) => pluginView(id, { version: '1.0.0' }));
    await act(() => host.load(plugins));

    await show(() => json({ plugins, skipped: [] }));

    await shows('healthy');
    expect(document.body.textContent).toBe('Pluginsbroken' + 'Version 1.0.0' + 'Its part in the web UI failed: It threw.' + 'healthy' + 'Version 1.0.0');
  });

  it('says why a plugin\'s reader and maker are not run, beside what else is wrong with it', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const plugins = [
      pluginView('broken', { version: '1.0.0', readerProblem: 'Its reader did not stop.', makerProblem: 'Its maker did not load.' }),
      pluginView('healthy', { version: '1.0.0', moduleUrl: null }),
    ];
    await act(() => host.load(plugins));

    await show(() => json({ plugins, skipped: [] }));

    await shows('healthy');
    expect(document.body.textContent).toBe(
      'Pluginsbroken' + 'Version 1.0.0' + 'Its part in the web UI failed: It threw.' + 'Its reader did not stop.' + 'Its maker did not load.' + 'healthy' + 'Version 1.0.0',
    );
  });

  it('says why each of a plugin\'s background services does not run, two that say the same too', async () => {
    const logged = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const sync = 'Its background service Sync could not be started: No connection.';
    const plugins = [
      pluginView('failing', { version: '1.0.0', hostedServiceProblems: [sync, sync, 'Its background service Mail stopped: Refused.'] }),
      pluginView('healthy', { version: '1.0.0', hostedServiceProblems: [] }),
    ];

    await show(() => json({ plugins, skipped: [] }));

    await shows('healthy');
    expect(document.body.textContent).toBe('Pluginsfailing' + 'Version 1.0.0' + sync + sync + 'Its background service Mail stopped: Refused.' + 'healthy' + 'Version 1.0.0');
    // React's, of two with one key, which it may drop.
    expect(logged.mock.calls.filter(([message]) => String(message).includes('same key'))).toEqual([]);
  });

  it('says why when they cannot be loaded', async () => {
    await show(() => json({ message: 'The server is busy.' }, 503));

    await shows('The server is busy.');
  });
});
