// @vitest-environment happy-dom
import { act, type ReactElement } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { RunningPlugin } from '../lib/plugins/pluginHost';
import { button, dialogTitles, textOf } from '../test/dom';
import { json, stubServer } from '../test/fakeServer';
import { shelfDirectory, shelfFile } from '../test/shelfFiles';
import { renderShelfPage, row, signIn } from '../test/shelfPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

/** The toasts shown, by kind: a plain one draws itself from a function of the toast. */
const toast = vi.hoisted(() => Object.assign(vi.fn<(message: unknown) => string>(() => ''), {
  success: vi.fn<(message: unknown) => string>(() => ''),
  error: vi.fn<(message: unknown) => string>(() => ''),
  dismiss: vi.fn(),
}));
vi.mock('react-hot-toast', () => ({ default: toast, toast }));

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

const LINK = '/s/k7Qm2xPa9cZt';

describe('sharing from the shelf page', () => {
  let leave: () => void;
  let sent: string[];
  let refusal: Response | null;
  let copied: string[];

  /** A browser's clipboard, which writes plain text, or none, as over plain HTTP. */
  function useClipboard(offered: boolean): void {
    Object.defineProperty(navigator, 'clipboard', {
      configurable: true,
      value: offered ? { writeText: async (text: string) => void copied.push(text) } : undefined,
    });
    vi.stubGlobal('ClipboardItem', undefined);
  }

  beforeEach(() => {
    signIn();
    refusal = null;
    copied = [];
    useClipboard(true);
    sent = stubServer(async (request) => {
      const url = new URL(request.url);
      if (url.pathname === '/api/shelves/docs/entries') return json(listing(url.searchParams.get('path')!));
      if (url.pathname === '/api/shelves/docs/directories/encryption') return json({ encryptedBy: null });
      if (url.pathname === '/api/shelves/docs/share-link') {
        if (refusal) return refusal;
        return json({ id: 'l1', url: LINK, entry: 'file', opens: url.searchParams.get('opens'), expiresAt: '2026-12-01T00:00:00Z' });
      }
      return json({ message: 'Not here.' }, 404);
    });
  });

  afterEach(() => {
    leave();
    Reflect.deleteProperty(navigator, 'clipboard');
    toast.mockClear();
    toast.success.mockClear();
    toast.error.mockClear();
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

  /** Opens the dialog of `a.txt` from its menu. */
  async function share(): Promise<void> {
    await open('/shelves/docs', 'a.txt');
    click(document.querySelector('button[aria-label="Actions for a.txt"]')!);
    click(button('Share…')!);
  }

  it('copies the link it made, whole, and says until when it works', async () => {
    const said = toast.success;
    await share();

    click(button('Copy link')!);

    await vi.waitFor(() => expect(said).toHaveBeenCalledTimes(1));
    expect(copied).toEqual([new URL(LINK, window.location.origin).href]);
    expect(textOf(said.mock.calls[0][0] as ReactElement)).toMatch(/^Copied a link to a\.txt\.Anyone with it can open it until .+, unless it is revoked in the shelf's settings, under Links\.$/);
  });

  it('shows the link to copy by hand where the browser has no clipboard, as over plain HTTP', async () => {
    useClipboard(false);
    const said = toast;
    const shown = toast.success;
    await share();

    click(button('Copy link')!);

    await vi.waitFor(() => expect(sent.some((request) => request.startsWith('POST /api/shelves/docs/share-link'))).toBe(true));
    await vi.waitFor(() => expect(said).toHaveBeenCalledTimes(1));
    expect(shown).not.toHaveBeenCalled();
    const drawn = draw(said.mock.calls[0][0] as (t: { id: string }) => ReactElement);
    expect(drawn.querySelector('input')?.value).toBe(new URL(LINK, window.location.origin).href);
    expect(drawn.textContent).toContain('Anyone with it can open it until');
  });

  it.each([
    [409, 'a.txt is encrypted with a password, so it is opened in a client that has the password, never by a link.'],
    [400, 'A link works for at most 7 days.'],
  ])('says why the server refused to make the link (%i), and copies nothing', async (status, message) => {
    const said = toast.error;
    refusal = json({ message }, status);
    await share();

    click(button('Copy link')!);

    await vi.waitFor(() => expect(said).toHaveBeenCalledWith(message));
    expect(copied).toEqual([]);
  });

  it('makes the link when the dialog is sent with Enter', async () => {
    await share();
    const chosen = Array.from(document.querySelectorAll<HTMLInputElement>('[role="dialog"] input')).find((input) => input.checked)!;

    act(() => {
      chosen.closest('form')!.requestSubmit();
    });

    await vi.waitFor(() => expect(sent.filter((request) => request.startsWith('POST /api/shelves/docs/share-link'))).toHaveLength(1));
  });

  /** What a toast that draws itself draws. */
  function draw(message: (t: { id: string }) => ReactElement): HTMLElement {
    const drawn = document.body.appendChild(document.createElement('div'));
    act(() => createRoot(drawn).render(message({ id: 't' })));
    return drawn;
  }
});
