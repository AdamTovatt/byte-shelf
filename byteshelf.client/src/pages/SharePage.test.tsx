// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SharePage } from './SharePage';
import { usePluginDocuments } from '../hooks/usePluginDocuments';
import type { Viewer, ViewerProps } from '../lib/preview/viewerRegistry';
import { saveTokens } from '../services/authService';
import type { Share, SharedFile, SharedFolderListing } from '../services/shareService';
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

  /** Answers the page's reads: what the link shares, the folder listings by path, and no plugins. */
  function serve(share: Share | null, listings: Record<string, SharedFolderListing> = {}): void {
    sent = stubServer(async (request) => {
      const url = new URL(request.url);
      if (url.pathname === `/api/shares/${CODE}`) {
        return share ? Response.json(share) : Response.json({ message: 'This link is not valid, has run out or was revoked.', code: 'not_found' }, { status: 404 });
      }
      if (url.pathname === `/api/shares/${CODE}/entries`) return Response.json(listings[url.searchParams.get('path') ?? '/']);
      if (url.pathname === `/api/shares/${CODE}/plugins`) return Response.json({ plugins: [] });
      if (url.pathname === `/api/shares/${CODE}/documents`) return Response.json({ contents: { notes: { words: 'apple' } } });
      if (url.pathname === `/api/shares/${CODE}/content`) return new Response('the notes', { headers: { 'Content-Type': 'text/plain' } });
      return new Response(null, { status: 404 });
    });
  }

  async function open(address = `/s/${CODE}`): Promise<void> {
    await act(async () => root.render(
      <QueryClientProvider client={new QueryClient()}>
        <MemoryRouter initialEntries={[address]}>
          <Routes><Route path="/s/:code" element={<SharePage />} /></Routes>
        </MemoryRouter>
      </QueryClientProvider>,
    ));
  }

  beforeEach(() => {
    added.viewers = [];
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
    expect(Array.from(container.querySelectorAll('nav a, nav span')).map((crumb) => crumb.textContent).filter(Boolean)).toEqual(expect.arrayContaining(['holiday', 'day 1']));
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

  it('says why a link that no longer works shows nothing', async () => {
    serve(null);

    await open();

    await shows('This link is not valid, has run out or was revoked.');
  });
});
