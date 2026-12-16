// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import toast from 'react-hot-toast';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, describe, expect, it, vi } from 'vitest';
import App from './App';
import { ThemeProvider } from './ui';
import { decryptBlob } from './lib/encryption/age';
import { leaveStartupToast } from './lib/startupToast';
import { clearTokens } from './services/authService';
import { button, dialogTitles, dropFiles, fill, press, shows, submitPassword, untilFound } from './test/dom';
import { json, stubServer } from './test/fakeServer';
import { signIn } from './test/shelfPage';
import { uploadShelf } from './test/uploadShelf';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let root: Root | null = null;

async function renderApp(url = '/'): Promise<void> {
  history.replaceState(null, '', url);
  const rendered = createRoot(document.body.appendChild(document.createElement('div')));
  root = rendered;
  await act(async () => rendered.render(<ThemeProvider><QueryClientProvider client={new QueryClient()}><App /></QueryClientProvider></ThemeProvider>));
}

afterEach(() => {
  act(() => root?.unmount());
  root = null;
  toast.remove();
  document.body.innerHTML = '';
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

it('shows the toast left for it as it starts', async () => {
  stubServer(async () => json({}));
  leaveStartupToast('Paired.');

  await renderApp();

  await shows('Paired.');
});

describe('a file replaced after its page is left', () => {
  let shelf: ReturnType<typeof uploadShelf>;

  /**
   * Drops a file, whose name a file with a password of its own has, on its folder, replaces that file from the
   * upload's row, and leaves for another page as its password is asked for.
   */
  async function replaceThenLeave(): Promise<void> {
    signIn();
    shelf = uploadShelf('/a');
    await shelf.put('a.txt', 'own');
    stubServer(async (request) => {
      const { pathname } = new URL(request.url);
      return pathname === '/api/shelves' ? json([]) : shelf.answer(request);
    });
    await renderApp('/shelves/docs/files/a');
    const row = await untilFound('[data-selectable-row]');

    await dropFiles(row, [new File(['new'], 'a.txt')]);
    await shows('A file with this name is already here.');
    await press('Replace');
    await shows('Unlock a.txt');
    await act(async () => document.querySelector<HTMLAnchorElement>('nav a[href="/"]')!.click());
    await vi.waitFor(() => expect(location.pathname).toBe('/'));
    expect(document.querySelector('[data-selectable-row]')).toBeNull();
  }

  it('is encrypted with the password asked for there', async () => {
    await replaceThenLeave();

    expect(dialogTitles()).toEqual(['Unlock a.txt']);
    await submitPassword('own');

    await vi.waitFor(() => expect(shelf.sent).toHaveLength(2), { timeout: 10_000 });
    expect(shelf.sent[1]).toMatchObject({ overwrite: true, encrypted: true });
    expect(await (await decryptBlob(shelf.sent[1].contents, 'own', '')).text()).toBe('new');
  }, 20_000);

  it('is not asked for once the person is signed out', async () => {
    vi.spyOn(window.location, 'reload').mockImplementation(() => undefined);
    await replaceThenLeave();

    await act(async () => {
      clearTokens();
      window.dispatchEvent(new StorageEvent('storage', { key: 'byteshelf_auth_refresh_token' }));
    });

    await vi.waitFor(() => expect(location.pathname).toBe('/login'));
    expect(dialogTitles()).toEqual([]);
    expect(button('Unlock')).toBeNull();
    expect(shelf.sent).toHaveLength(1);
  });
});

describe('a page asked for signed out', () => {
  it('signs the person in first, then brings them back to the page asked for', async () => {
    localStorage.clear();
    clearTokens();
    stubServer(async (request) => {
      const path = new URL(request.url).pathname;
      if (path === '/api/auth/login') return json({ token: 't', expiresAt: new Date(Date.now() + 3_600_000).toISOString(), refreshToken: 'r' });
      if (path === '/api/shelves') return json([]);
      if (path === '/api/users/me') return json({ id: 'u', email: 'ada@example.com', displayName: 'Ada', roles: [] });
      return json({});
    });

    // Home with a query of its own, which the way home without the return would drop.
    await renderApp('/?from=bookmark');
    await vi.waitFor(() => expect(location.pathname).toBe('/login'));
    fill('Email', 'ada@example.com');
    fill('Password', 'secret');
    await press('Sign in');

    await vi.waitFor(() => expect(`${location.pathname}${location.search}`).toBe('/?from=bookmark'));
  });

  it('signs someone not signed in in first on the consent page, then brings them back to it, the request still in its address', async () => {
    localStorage.clear();
    clearTokens();
    stubServer(async (request) => {
      const path = new URL(request.url).pathname;
      if (path === '/api/auth/login') return json({ token: 't', expiresAt: new Date(Date.now() + 3_600_000).toISOString(), refreshToken: 'r' });
      if (path === '/oauth/authorize/requests/req-1') {
        return json({ client: { clientId: 'client-7', clientName: 'Test agent' }, redirectUri: 'https://claude.ai/cb', expiresAt: new Date().toISOString() });
      }
      if (path === '/api/shelves') return json([]);
      return json({});
    });

    await renderApp('/connect?request=req-1');
    await vi.waitFor(() => expect(location.pathname).toBe('/login'));
    fill('Email', 'ada@example.com');
    fill('Password', 'secret');
    await press('Sign in');

    await shows('An app that calls itself Test agent asks to reach your shelves');
    expect(`${location.pathname}${location.search}`).toBe('/connect?request=req-1');
  });
});
