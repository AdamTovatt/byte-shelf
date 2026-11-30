// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ErrorBoundary } from '../components/ErrorBoundary';
import { PluginIdentity } from '../contexts/PluginIdentity';
import { DocumentsOf, usePluginDocuments, useSetPluginDocument, type PluginDocumentWrite } from './usePluginDocuments';
import { shareDocuments } from './useShareQueries';
import { NO_DOCUMENTS, shelfDocuments, type DocumentsSource } from '../lib/plugins/documentsSource';
import { invalidateResource } from '../lib/invalidate';
import { queryClient } from '../lib/queryClient';
import { queryKeys } from '../lib/queryKeys';
import { saveTokens } from '../services/authService';
import type { PluginFileDetails, ViewedFile } from '../services/shelfService';
import { installFakeWebLocks } from '../test/fakeWebLocks';
import { inAnHour, json, stubServer } from '../test/fakeServer';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const FILE = { id: 'f' } as ViewedFile;

const NONE = { contents: null, file: null, fileVersion: null };

function kept(fileDocument: Record<string, unknown> | null, fileVersion: number, contentsDocument: Record<string, unknown> | null = null): PluginFileDetails {
  return { name: 'Notes', contentsDocument, fileDocument, fileVersion, fields: [] };
}

describe('a plugin\'s documents about a file', () => {
  let container: HTMLElement;
  let root: Root;
  let read: ReturnType<typeof usePluginDocuments>;
  let set: ReturnType<typeof useSetPluginDocument>;
  let plugins: Record<string, PluginFileDetails>;
  let refusal: Response | null;
  let holdReads: Promise<void> | null;
  let file: ViewedFile;
  let source: DocumentsSource;
  let sent: string[];
  let bodies: unknown[];

  function Probe() {
    read = usePluginDocuments(file);
    set = useSetPluginDocument(file);
    return null;
  }

  function render() {
    return act(async () => root.render((
      <QueryClientProvider client={queryClient}>
        <DocumentsOf.Provider value={source}>
          <PluginIdentity id="notes"><Probe /></PluginIdentity>
        </DocumentsOf.Provider>
      </QueryClientProvider>
    )));
  }

  function write(change: PluginDocumentWrite) {
    return act(async () => set.mutateAsync(change));
  }

  beforeEach(() => {
    localStorage.clear();
    queryClient.clear();
    queryClient.setDefaultOptions({ queries: { ...queryClient.getDefaultOptions().queries, retry: false } });
    installFakeWebLocks();
    saveTokens({ token: 't', expiresAt: inAnHour(), refreshToken: 'r' });
    plugins = {};
    refusal = null;
    file = FILE;
    source = shelfDocuments('docs');
    holdReads = null;
    bodies = [];
    sent = stubServer(async (request) => {
      if (new URL(request.url).pathname === '/api/shares/Code12345678/documents') {
        return json({ contents: Object.fromEntries(Object.entries(plugins).flatMap(([id, { contentsDocument }]) => (contentsDocument ? [[id, contentsDocument]] : []))) });
      }
      if (request.method === 'PUT') {
        bodies.push(await request.json());
        return refusal ?? json(plugins.notes);
      }
      await holdReads;
      return json({ readable: true, readAt: null, plugins });
    });
    container = document.createElement('div');
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('are the plugin\'s own, read from the shelf the file is on', async () => {
    plugins = { notes: kept({ rating: 4 }, 3, { words: 'apple' }), other: kept({ rating: 1 }, 1) };
    await render();

    await vi.waitFor(() => expect(read.data).toEqual({ contents: { words: 'apple' }, file: { rating: 4 }, fileVersion: 3 }));
    expect(sent.map((request) => request.split(' ')[1])).toEqual(['/api/shelves/docs/files/metadata?id=f']);
  });

  it('are only what was found in the contents of a file a share link reaches, read through the link with no token', async () => {
    source = shareDocuments('Code12345678');
    plugins = { notes: kept({ rating: 4 }, 3, { words: 'apple' }), other: kept(null, 1, { words: 'pear' }) };
    await render();

    await vi.waitFor(() => expect(read.data).toEqual({ ...NONE, contents: { words: 'apple' } }));
    expect(sent).toEqual(['GET /api/shares/Code12345678/documents?id=f']);
  });

  it('are not written of a file a share link reaches, and no server is asked to', async () => {
    source = shareDocuments('Code12345678');
    await render();
    await vi.waitFor(() => expect(read.isSuccess).toBe(true));

    await expect(write({ document: { rating: 5 }, expectedVersion: 3 })).rejects.toThrow('Nothing is kept about a file shown here.');
    expect(sent).toEqual(['GET /api/shares/Code12345678/documents?id=f']);
  });

  it('are none where there is no source, as in the trash, and asked of no server, nor written', async () => {
    source = NO_DOCUMENTS;
    plugins = { notes: kept({ rating: 4 }, 3, { words: 'apple' }) };
    await render();

    await vi.waitFor(() => expect(read.data).toEqual(NONE));
    await expect(write({ document: { rating: 5 }, expectedVersion: 3 })).rejects.toThrow('Nothing is kept about a file shown here.');
    expect(sent).toEqual([]);
  });

  it('are none when the plugin keeps nothing about it', async () => {
    plugins = { other: kept({ rating: 1 }, 1) };
    await render();

    await vi.waitFor(() => expect(read.data).toEqual(NONE));
  });

  it('keep the version of one that was removed, to write over', async () => {
    plugins = { notes: kept(null, 2) };
    await render();

    await vi.waitFor(() => expect(read.data).toEqual({ ...NONE, fileVersion: 2 }));
  });

  it('are read again when another tab changes one', async () => {
    plugins = { notes: kept({ rating: 4 }, 1) };
    await render();
    await vi.waitFor(() => expect(read.data?.fileVersion).toBe(1));

    plugins = { notes: kept({ rating: 5 }, 2) };
    act(() => invalidateResource('shelf-contents'));

    await vi.waitFor(() => expect(read.data).toEqual({ ...NONE, file: { rating: 5 }, fileVersion: 2 }));
  });

  it('are written over the version named, and what was written is there before it is read again', async () => {
    plugins = { notes: kept({ rating: 4 }, 1), other: kept({ rating: 1 }, 1) };
    await render();
    await vi.waitFor(() => expect(read.data?.fileVersion).toBe(1));
    let release = () => {};
    holdReads = new Promise((resolve) => { release = resolve; });

    plugins = { ...plugins, notes: kept({ rating: 5 }, 2) };
    await expect(write({ document: { rating: 5 }, expectedVersion: 1 })).resolves.toEqual({ ...NONE, file: { rating: 5 }, fileVersion: 2 });

    expect(bodies).toEqual([{ document: { rating: 5 }, expectedVersion: 1 }]);
    expect(sent.filter((request) => request.startsWith('PUT')).map((request) => request.split(' ')[1])).toEqual(['/api/shelves/docs/files/plugin-metadata?id=f&plugin=notes']);
    await vi.waitFor(() => expect(read.data).toEqual({ ...NONE, file: { rating: 5 }, fileVersion: 2 }));
    expect(Object.keys(queryClient.getQueryData<Record<string, unknown>>(queryKeys.shelfContents.pluginDocuments('docs', 'f'))!)).toEqual(['notes', 'other']);
    release();
  });

  it('are removed by writing null', async () => {
    plugins = { notes: kept({ rating: 4 }, 1) };
    await render();
    await vi.waitFor(() => expect(read.data?.fileVersion).toBe(1));

    plugins = { notes: kept(null, 2) };
    await write({ document: null, expectedVersion: 1 });

    expect(bodies).toEqual([{ document: null, expectedVersion: 1 }]);
    await vi.waitFor(() => expect(read.data).toEqual({ ...NONE, fileVersion: 2 }));
  });

  it('are read again when a write is refused, to write over what is there', async () => {
    plugins = { notes: kept({ rating: 4 }, 1) };
    await render();
    await vi.waitFor(() => expect(read.data?.fileVersion).toBe(1));

    plugins = { notes: kept({ rating: 2 }, 2) };
    refusal = json({ message: 'It was changed.' }, 409);
    await expect(write({ document: { rating: 5 }, expectedVersion: 1 })).rejects.toMatchObject({ status: 409 });

    await vi.waitFor(() => expect(read.data).toEqual({ ...NONE, file: { rating: 2 }, fileVersion: 2 }));
  });

  it('have no contents once the file is encrypted, whatever was read before', async () => {
    plugins = { notes: kept({ rating: 4 }, 1, { words: 'apple' }) };
    await render();
    await vi.waitFor(() => expect(read.data?.contents).toEqual({ words: 'apple' }));

    file = { ...FILE, encrypted: true };
    holdReads = new Promise(() => {});
    await render();

    expect(read.data).toEqual({ ...NONE, file: { rating: 4 }, fileVersion: 1 });
  });

  it('are written for the first time over no version', async () => {
    await render();
    await vi.waitFor(() => expect(read.data).toEqual(NONE));

    plugins = { notes: kept({ rating: 5 }, 1) };
    await write({ document: { rating: 5 }, expectedVersion: null });

    expect(bodies).toEqual([{ document: { rating: 5 }, expectedVersion: null }]);
  });

  it('are written before any are read, leaving what is read whole', async () => {
    let release = () => {};
    holdReads = new Promise((resolve) => { release = resolve; });
    await render();

    plugins = { notes: kept({ rating: 5 }, 1), other: kept({ rating: 1 }, 1) };
    await write({ document: { rating: 5 }, expectedVersion: null });

    expect(queryClient.getQueryData(queryKeys.shelfContents.pluginDocuments('docs', 'f'))).toBeUndefined();
    release();
    await vi.waitFor(() => expect(read.data?.fileVersion).toBe(1));
  });

  it.each([
    ['read', () => void usePluginDocuments(FILE)],
    ['written', () => void useSetPluginDocument(FILE)],
  ])('cannot be %s but in what a plugin draws', async (_, use) => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    function Outside() {
      use();
      return null;
    }

    await act(async () => root.render(<QueryClientProvider client={queryClient}><ErrorBoundary fallback="It failed."><Outside /></ErrorBoundary></QueryClientProvider>));

    expect(container.textContent).toBe('It failed.');
    expect(sent).toEqual([]);
  });
});
