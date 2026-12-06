// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SharePage } from './SharePage';
import { useEffect } from 'react';
import { usePluginDocuments } from '../hooks/usePluginDocuments';
import { pluginHost } from '../lib/plugins/pluginHost';
import type { Viewer, ViewerProps } from '../lib/preview/viewerRegistry';
import { saveTokens } from '../services/authService';
import type { Share, SharedFile, SharedFolderListing } from '../services/shareService';
import { stubTabs } from '../test/browser';
import { inAnHour, stubServer } from '../test/fakeServer';
import { installFakeWebLocks } from '../test/fakeWebLocks';
import { dialogTitles, shows } from '../test/dom';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

/** Viewers a test adds as a plugin's, over those the page has. */
const added = vi.hoisted(() => ({ viewers: [] as Viewer[] }));
vi.mock('../hooks/useViewers', async (original) => {
  const actual = await original<typeof import('../hooks/useViewers')>();
  return { useViewers: () => actual.useViewers().with('notes', added.viewers) };
});

/** The files saved here, by the address one was saved from or the name a blob was saved under, as plain HTTP saves it. */
const saved = vi.hoisted(() => [] as string[]);
vi.mock('../lib/localBlobs', async (original) => ({
  ...(await original<typeof import('../lib/localBlobs')>()),
  saveFrom: (href: string) => void saved.push(href),
  saveBlob: (_blob: Blob, name: string) => void saved.push(name),
}));

const CODE = 'Code12345678';

const NOTES: SharedFile = {
  id: 'f1',
  name: 'notes.txt',
  path: '/notes.txt',
  contentType: 'text/plain',
  sizeBytes: 2048,
  sha256: 'ab',
  updatedAt: '2026-11-30T10:00:00Z',
};

const EXPIRES_AT = '2026-12-01T10:00:00Z';

describe('a share link\'s page', () => {
  let root: Root;
  let container: HTMLDivElement;
  let sent: string[];

  /**
   * Answers the page's reads: what the link shares, or why not (made anew for each ask), the folder listings by
   * path, and `plugins`; a path with no listing is one the link does not reach.
   */
  function serve(share: Share | (() => Response) | null, listings: Record<string, SharedFolderListing> = {}, plugins: unknown[] = []): void {
    sent = stubServer(async (request) => {
      const url = new URL(request.url);
      if (url.pathname === `/api/shares/${CODE}`) {
        if (typeof share === 'function') return share();
        return share ? Response.json(share) : Response.json({ message: 'This link is not valid, has run out or was revoked.', code: 'not_found' }, { status: 404 });
      }
      if (url.pathname === `/api/shares/${CODE}/entries`) {
        const listing = listings[url.searchParams.get('path') ?? '/'];
        return listing ? Response.json(listing) : Response.json({ message: 'This link reaches no such folder.', code: 'not_found' }, { status: 404 });
      }
      if (url.pathname === `/api/shares/${CODE}/plugins`) return Response.json({ plugins });
      if (url.pathname === `/api/shares/${CODE}/documents`) return Response.json({ contents: { notes: { words: 'apple' } } });
      if (url.pathname === `/api/shares/${CODE}/content`) return new Response('the notes', { headers: { 'Content-Type': 'text/plain' } });
      return new Response(null, { status: 404 });
    });
  }

  async function open(address = `/s/${CODE}`): Promise<void> {
    await act(async () => root.render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retryDelay: 0 } } })}>
        <MemoryRouter initialEntries={[address]}>
          <Routes><Route path="/s/:code" element={<SharePage />} /></Routes>
        </MemoryRouter>
      </QueryClientProvider>,
    ));
  }

  beforeEach(() => {
    added.viewers = [];
    saved.length = 0;
    localStorage.clear();
    installFakeWebLocks();
    container = document.body.appendChild(document.createElement('div'));
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    document.body.innerHTML = '';
    vi.unstubAllGlobals();
  });

  it('shows a shared file by its name and size, to download, and when the link stops working', async () => {
    serve({ entry: 'file', name: 'notes.txt', expiresAt: EXPIRES_AT, file: NOTES });

    await open();
    await shows('the notes');

    expect(container.querySelector('h1')?.textContent).toBe('notes.txt');
    expect(container.textContent).toContain('2 KiB · shared with you from ByteShelf');
    expect(Array.from(container.querySelectorAll('button')).map((button) => button.textContent)).toContain('Download');
    expect(container.textContent).toContain('This link works until');
  });

  it('shows the file on black in the dark theme, as the app\'s preview does, so that it reads there', async () => {
    serve({ entry: 'file', name: 'notes.txt', expiresAt: EXPIRES_AT, file: NOTES });

    await open();
    await shows('the notes');

    const shown = Array.from(container.querySelectorAll('*')).find((element) => element.children.length === 0 && element.textContent === 'the notes');
    expect(shown?.closest('[data-theme="dark"]')).not.toBeNull();
    expect(container.querySelector('h1')?.closest('[data-theme="dark"]')).toBeNull();
  });

  it('reads only through the link, with no token, whoever is signed in', async () => {
    saveTokens({ token: 't', expiresAt: inAnHour(), refreshToken: 'r' });
    serve({ entry: 'file', name: 'notes.txt', expiresAt: EXPIRES_AT, file: NOTES });

    await open();
    await shows('the notes');

    expect(sent.length).toBeGreaterThan(0);
    const throughTheLink = new RegExp(`^GET /api/shares/${CODE}(/(plugins|content\\?id=f1))?$`);
    expect(sent.filter((request) => !throughTheLink.test(request))).toEqual([]);
  });

  it('gives a plugin\'s viewer what plugins found in the file\'s contents, read through the link', async () => {
    function Found({ file }: ViewerProps) {
      const { data } = usePluginDocuments(file);
      return <p>{data ? `found ${String(data.contents?.words)}` : 'reading'}</p>;
    }
    added.viewers = [{ id: 'found', mediaTypes: ['text/plain'], extensions: [], component: Found }];
    serve({ entry: 'file', name: 'notes.txt', expiresAt: EXPIRES_AT, file: NOTES });

    await open();
    await shows('found apple');

    expect(sent).toContain(`GET /api/shares/${CODE}/documents?id=f1`);
  });

  it('lists a shared folder\'s folders with what each holds and its files with their sizes, from crumbs at the shared folder', async () => {
    serve({ entry: 'folder', name: 'holiday', expiresAt: EXPIRES_AT }, {
      '/': { name: 'holiday', path: '/', folders: [{ name: 'day 1', path: '/day 1', itemCount: 3 }], files: [NOTES] },
    });

    await open();
    await shows('day 1');

    expect(container.querySelector('h1')?.textContent).toBe('holiday');
    expect(container.textContent).toContain('A folder shared with you from ByteShelf');
    expect(container.textContent).toContain('3 items');
    expect(container.textContent).toContain('2 KiB');
    expect(container.querySelector('[aria-label="Download notes.txt"]')).not.toBeNull();
    expect(container.querySelector('nav')?.textContent).toBe('holiday');
    // A link, which opens in a tab of its own too.
    expect(container.querySelector('a[aria-label="Open the folder day 1"]')?.getAttribute('href')).toBe(`/s/${CODE}?path=%2Fday+1`);
  });

  it('lists a folder below the shared one by its path from it, with crumbs down to it', async () => {
    serve({ entry: 'folder', name: 'holiday', expiresAt: EXPIRES_AT }, {
      '/day 1': { name: 'day 1', path: '/day 1', folders: [], files: [{ ...NOTES, id: 'f2', name: 'b.txt', path: '/day 1/b.txt' }] },
    });

    await open(`/s/${CODE}?path=${encodeURIComponent('/day 1')}`);
    await shows('b.txt');

    expect(sent).toContain(`GET /api/shares/${CODE}/entries?path=%2Fday%201`);
    expect(crumbs()).toEqual([['holiday', `/s/${CODE}`], ['day 1', null]]);
  });

  it('shows a file of a shared folder in the preview, to view and save alone', async () => {
    serve({ entry: 'folder', name: 'holiday', expiresAt: EXPIRES_AT }, { '/': { name: 'holiday', path: '/', folders: [], files: [NOTES] } });
    await open();
    await shows('notes.txt');

    await act(async () => Array.from(container.querySelectorAll('button')).find((button) => button.textContent?.includes('notes.txt'))?.click());
    await shows('the notes');

    expect(dialogTitles()).toEqual(['notes.txt']);
    expect(Array.from(document.querySelectorAll('[role="dialog"] button')).map((button) => button.getAttribute('aria-label')).filter(Boolean))
      .toEqual(expect.not.arrayContaining(['Details']));
  });

  describe('the preview of a shared folder\'s files', () => {
    /** Notes a viewer takes, and an archive none does, between them. */
    const FILES: SharedFile[] = [
      { ...NOTES, id: 'a', name: 'a.txt', path: '/a.txt' },
      { ...NOTES, id: 'z', name: 'z.zip', path: '/z.zip', contentType: 'application/zip' },
      { ...NOTES, id: 'c', name: 'c.txt', path: '/c.txt' },
    ];

    beforeEach(() => serve({ entry: 'folder', name: 'holiday', expiresAt: EXPIRES_AT }, { '/': { name: 'holiday', path: '/', folders: [], files: FILES } }));
    afterEach(() => vi.restoreAllMocks());

    it('steps by the arrow keys through the files a viewer takes, past one none takes', async () => {
      await open(`/s/${CODE}?preview=a`);
      await previews({ name: 'a.txt', position: '1 of 2' });

      press('ArrowRight');
      await previews({ name: 'c.txt', position: '2 of 2' });

      press('ArrowLeft');
      await previews({ name: 'a.txt', position: '1 of 2' });
    });

    it('steps by the buttons beside where the file stands, each only where there is a file to go to', async () => {
      await open(`/s/${CODE}?preview=c`);
      await previews({ name: 'c.txt', position: '2 of 2' });
      expect(stepButton('Next file').disabled).toBe(true);

      await act(async () => stepButton('Previous file').click());

      await previews({ name: 'a.txt', position: '1 of 2' });
      expect(stepButton('Previous file').disabled).toBe(true);
    });

    it('opens a file no viewer takes in a new tab, through the link, rather than the preview', async () => {
      const tabs = stubTabs();
      await open();
      await shows('z.zip');

      expect(row('z.zip').title).toContain('new tab');
      expect(row('a.txt').title).not.toContain('new tab');
      await act(async () => row('z.zip').click());

      await vi.waitFor(() => expect(tabs).toHaveLength(1));
      expect(sent).toContain(`GET /api/shares/${CODE}/content?id=z`);
      expect(previewed()).toBeNull();
    });

    function press(key: string): void {
      act(() => {
        document.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
      });
    }

    function row(name: string): HTMLButtonElement {
      return Array.from(container.querySelectorAll('button')).find((button) => button.textContent?.includes(name))!;
    }

    function stepButton(label: string): HTMLButtonElement {
      return document.querySelector<HTMLButtonElement>(`[role="dialog"] button[aria-label="${label}"]`)!;
    }

    /** The file in the preview by its name, and where it stands among the files it steps through; null with no preview. */
    function previewed(): { name: string; position: string | undefined } | null {
      const dialog = document.querySelector('[role="dialog"]');
      if (!dialog) return null;
      const position = [...dialog.querySelectorAll('span')].map((span) => span.textContent!).find((text) => /^\d+ of \d+\+?$/.test(text));
      return { name: dialog.querySelector('h2')!.textContent!, position };
    }

    function previews(expected: ReturnType<typeof previewed>): Promise<void> {
      return vi.waitFor(async () => {
        await act(async () => {});
        expect(previewed()).toEqual(expected);
      });
    }
  });

  it('says why a link that no longer works shows nothing', async () => {
    serve(null);

    await open();

    await shows('This link is not valid, has run out or was revoked.');
  });

  it('opens a folder below by its row, and goes back up by its crumbs', async () => {
    serve({ entry: 'folder', name: 'holiday', expiresAt: EXPIRES_AT }, {
      '/': { name: 'holiday', path: '/', folders: [{ name: 'day 1', path: '/day 1', itemCount: 1 }], files: [] },
      '/day 1': { name: 'day 1', path: '/day 1', folders: [], files: [{ ...NOTES, id: 'f2', name: 'b.txt', path: '/day 1/b.txt' }] },
    });
    await open();
    await shows('1 item');

    await act(async () => container.querySelector<HTMLAnchorElement>('a[aria-label="Open the folder day 1"]')!.click());
    await shows('b.txt');
    expect(crumbs()).toEqual([['holiday', `/s/${CODE}`], ['day 1', null]]);

    await act(async () => container.querySelector<HTMLAnchorElement>('nav a')!.click());
    await shows('1 item');
    expect(container.textContent).not.toContain('b.txt');
    expect(crumbs()).toEqual([['holiday', null]]);
  });

  it('says a shared folder with nothing in it is empty', async () => {
    serve({ entry: 'folder', name: 'holiday', expiresAt: EXPIRES_AT }, { '/': { name: 'holiday', path: '/', folders: [], files: [] } });

    await open();

    await shows('This folder is empty.');
  });

  it('says why a folder below could not be read, and a preview of a file in it says so too rather than loading', async () => {
    serve({ entry: 'folder', name: 'holiday', expiresAt: EXPIRES_AT });

    await open(`/s/${CODE}?path=${encodeURIComponent('/gone')}&preview=f1`);

    await shows('This link reaches no such folder.');
    expect(container.querySelector('[role="alert"]')?.textContent).toBe('This link reaches no such folder.');
    expect(dialogTitles()).toEqual(['Preview']);
    expect(document.querySelector('[role="dialog"]')?.textContent).toContain('This link reaches no such folder.');
  });

  it('closes the preview of a file the folder no longer holds', async () => {
    serve({ entry: 'folder', name: 'holiday', expiresAt: EXPIRES_AT }, { '/': { name: 'holiday', path: '/', folders: [], files: [NOTES] } });

    await open(`/s/${CODE}?preview=gone`);
    await shows('notes.txt');

    await vi.waitFor(() => expect(dialogTitles()).toEqual([]));
  });

  it('saves a file of a shared folder from its row, through the link', async () => {
    serve({ entry: 'folder', name: 'holiday', expiresAt: EXPIRES_AT }, { '/': { name: 'holiday', path: '/', folders: [], files: [NOTES] } });
    await open();
    await shows('notes.txt');

    await act(async () => container.querySelector<HTMLButtonElement>('button[aria-label="Download notes.txt"]')!.click());

    // Read whole over plain HTTP, as the tests' page is, through the link.
    await vi.waitFor(() => expect(saved).toEqual(['notes.txt']));
    expect(sent).toContain(`GET /api/shares/${CODE}/content?id=f1`);
  });

  it('says why a link to what was encrypted since shows nothing', async () => {
    serve(() => Response.json({ message: 'What this link shares is encrypted with a password.', code: 'conflict' }, { status: 409 }));

    await open();

    await shows('What this link shares is encrypted with a password.');
  });

  it('shows a file link\'s file whatever folder its address names', async () => {
    serve({ entry: 'file', name: 'notes.txt', expiresAt: EXPIRES_AT, file: NOTES });

    await open(`/s/${CODE}?path=${encodeURIComponent('/elsewhere')}`);
    await shows('the notes');

    expect(sent.filter((request) => request.includes('/entries'))).toEqual([]);
  });

  it('loads the plugins the link\'s own list names, and never the signed-in app\'s list', async () => {
    saveTokens({ token: 't', expiresAt: inAnHour(), refreshToken: 'r' });
    const load = vi.spyOn(pluginHost, 'load').mockResolvedValue();
    const listed = [{ id: 'notes', moduleUrl: '/plugins/notes/plugin.js', stylesheetUrl: null }];
    serve({ entry: 'file', name: 'notes.txt', expiresAt: EXPIRES_AT, file: NOTES }, {}, listed);

    await open();

    await vi.waitFor(() => expect(load).toHaveBeenCalledWith(listed));
    expect(sent.filter((request) => request.includes('/api/plugins'))).toEqual([]);
  });

  it('keeps the page when a viewer throws as it goes, as the preview of a file closes', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    function Throwing() {
      useEffect(() => () => {
        throw new Error('Could not let go.');
      }, []);
      return <p>shown by throwing</p>;
    }
    added.viewers = [{ id: 'throwing', mediaTypes: ['text/plain'], extensions: [], component: Throwing }];
    serve({ entry: 'folder', name: 'holiday', expiresAt: EXPIRES_AT }, { '/': { name: 'holiday', path: '/', folders: [], files: [NOTES] } });
    await open(`/s/${CODE}?preview=f1`);
    await shows('shown by throwing');

    await act(async () => document.querySelector<HTMLButtonElement>('[role="dialog"] button[aria-label="Close"]')!.click());

    await shows('notes.txt');
    expect(container.querySelector('h1')?.textContent).toBe('holiday');
  });

  /** The crumbs, each by its text and where it links to; null for the last, which is where the page is. */
  function crumbs(): [string, string | null][] {
    return Array.from(container.querySelectorAll('nav li:not([aria-hidden])')).map((crumb) => [crumb.textContent ?? '', crumb.querySelector('a')?.getAttribute('href') ?? null]);
  }
});
