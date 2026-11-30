// @vitest-environment happy-dom
import { act } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { RunningPlugin } from '../lib/plugins/pluginHost';
import { button, dialogTitles } from '../test/dom';
import { json, stubServer } from '../test/fakeServer';
import { shelfDirectory, shelfFile } from '../test/shelfFiles';
import { renderShelfPage, row, signIn } from '../test/shelfPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../hooks/usePluginHost', () => ({
  usePluginHost: () => ({ plugins: [] as RunningPlugin[], failures: new Map<string, string>() }),
  usePluginsSettled: () => true,
  usePluginsAwaited: () => false,
}));

const SECRET = shelfDirectory('/secret', { encrypted: true });

/** The root holds a plain file, an encrypted one and two folders; /secret is encrypted and holds a plain file, as one stored before it was. */
function listing(path: string) {
  if (path === '/secret') {
    return { directory: SECRET, directories: [], files: [shelfFile('inside.txt', { path: '/secret/inside.txt' })], encryptedBy: { directory: SECRET, check: 'check' } };
  }

  return {
    directory: shelfDirectory('/'),
    directories: [
      { directory: shelfDirectory('/photos'), sizeBytes: 0, fileCount: 0, encryptedFileCount: 0 },
      { directory: SECRET, sizeBytes: 5, fileCount: 1, encryptedFileCount: 0 },
    ],
    files: [shelfFile('a.txt'), shelfFile('locked.txt', { encrypted: true })],
  };
}

describe('sharing from the shelf page', () => {
  let leave: () => void;
  let sent: string[];

  beforeEach(() => {
    signIn();
    sent = stubServer(async (request) => {
      const url = new URL(request.url);
      if (url.pathname === '/api/shelves/docs/entries') return json(listing(url.searchParams.get('path')!));
      if (url.pathname === '/api/shelves/docs/directories/encryption') return json({ encryptedBy: null });
      if (url.pathname === '/api/shelves/docs/share-link') {
        return json({ id: 'l1', url: '/s/k7Qm2xPa9cZt', entry: 'file', opens: url.searchParams.get('opens'), expiresAt: '2026-12-01T00:00:00Z' });
      }
      return json({ message: 'Not here.' }, 404);
    });
  });

  afterEach(() => {
    leave();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  async function open(url: string, first: string): Promise<void> {
    ({ leave } = await renderShelfPage(url));
    await vi.waitFor(() => expect(row(first)).not.toBeNull());
  }

  function click(target: Element): void {
    act(() => {
      target.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }));
    });
  }

  /** Whether the menu of the row `name` offers Share…, with the menu closed again after. */
  function offersShare(name: string): boolean {
    const menu = document.querySelector(`button[aria-label="Actions for ${name}"]`)!;
    click(menu);
    const offered = button('Share…') !== null;
    act(() => {
      document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    });
    return offered;
  }

  it.each([['a.txt', true], ['photos', true], ['locked.txt', false], ['secret', false]])(
    'offers Share… for a plain file or folder, and nothing encrypted: %s, %s',
    async (name, offered) => {
      await open('/shelves/docs', 'a.txt');

      expect(offersShare(name)).toBe(offered);
    },
  );

  it('offers no Share… for a file inside an encrypted folder, whose link would reach nothing', async () => {
    await open('/shelves/docs/files/secret', 'inside.txt');

    expect(offersShare('inside.txt')).toBe(false);
  });

  it('makes the link with what the dialog was given', async () => {
    await open('/shelves/docs', 'a.txt');
    click(document.querySelector('button[aria-label="Actions for a.txt"]')!);
    click(button('Share…')!);
    expect(dialogTitles()).toEqual(['Share a.txt']);

    click(Array.from(document.querySelectorAll('label')).find((label) => label.textContent?.startsWith('Just the file'))!);
    click(button('7 days')!);
    click(button('Copy link')!);

    await vi.waitFor(() => expect(sent).toContain('POST /api/shelves/docs/share-link?id=a.txt&opens=file&expiresInMinutes=10080 Bearer t'));
    expect(dialogTitles()).toEqual([]);
  });
});
