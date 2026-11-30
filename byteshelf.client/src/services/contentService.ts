// A file's contents, as the web UI reads, opens and saves them. A shelf's never through a public link: a
// navigation (a tab, a save) or an element that loads a file (an image, a player, a frame) carries the
// session's token in a cookie the server sets at sign-in and renewal, and a fetch carries it in the header.
// A share link's page reads what the link shares through the link alone, with no token (`sharedContent`).

import { apiUrl, authorizedFetch, throwIfFailed } from './apiClient';
import { hasFreshCookie } from './authService';
import { fetchEncryptedFolder, type EncryptedFolder } from './encryptionService';
import type { DerivedKind, ViewedFile } from './shelfService';

/**
 * Whether this page opens, saves and previews a file by its address, its token in the session's cookie.
 * That cookie is `Secure`, so a browser keeps it only over HTTPS or on localhost; anywhere else the
 * contents are fetched with the header and shown or saved from a blob, as an encrypted file's are.
 */
export function opensByNavigation(): boolean {
  return window.isSecureContext;
}

/**
 * Whether a file is opened, saved and previewed from a blob of its contents read here rather than by
 * its address: an encrypted one, decrypted only in the page, and any file where the page cannot keep
 * the session's cookie (`opensByNavigation`).
 */
export function isBlobBacked(file: ViewedFile): boolean {
  return file.encrypted || !opensByNavigation();
}

/**
 * Where a file's contents are read from, opened and saved: the shelf as it is (`liveContent`), one
 * deletion in its trash (`deletedContent`), which gives a file back without restoring it, or what a share
 * link reaches (`sharedContent`).
 */
export interface ContentSource {
  /**
   * The file's address, where a navigation opens it, or saves it with `download`, and an element loads it:
   * the session's cookie, renewed first when it must be, carries its token.
   */
  navigationUrl: (id: string, download: boolean) => Promise<string>;
  /** The file's stored bytes, with the session's token in the header; `signal` aborts the download. */
  read: (id: string, signal?: AbortSignal) => Promise<Blob>;
  /** The file's stored bytes from `start` up to, not including, `end` (or its end when that comes first). */
  readRange: (id: string, start: number, end: number, signal?: AbortSignal) => Promise<Blob>;
  /**
   * The file's stored bytes as a stream, read only as far as the caller reads; `signal` aborts the
   * download, so a caller that needs only the start stops it there.
   */
  open: (id: string, signal: AbortSignal) => Promise<ReadableStream<Uint8Array>>;
  /** One of the files plugins made from the file. */
  derived: (id: string, kind: DerivedKind) => DerivedSource;
  /** The encrypted folder whose password opens an encrypted file; null when the file has its own. */
  encryptedFolderOf: (file: ViewedFile) => Promise<EncryptedFolder | null>;
}

/** Where one of the files plugins made from a file is read from. */
export interface DerivedSource {
  /**
   * Its address, where an element loads it, with the session's cookie, renewed first when it must be. Another
   * `version` is another address, so that the browser, which shows its copy for an hour, never shows another's.
   */
  navigationUrl: (version: string) => Promise<string>;
  /** What tells it from any other that was or will be at its place. */
  version: (signal: AbortSignal) => Promise<string>;
  /** Its bytes, with the session's token in the header. */
  read: (signal: AbortSignal) => Promise<Blob>;
}

/** The shelf's live files. */
export function liveContent(shelf: string): ContentSource {
  return {
    navigationUrl: (id, download) => withFreshCookie(apiUrl('/api/open/{shelf}/content', { shelf }, contentQuery(id, download))),
    ...readsOf((id) => apiUrl('/api/shelves/{shelf}/content', { shelf }, contentQuery(id, false)), authorizedRequest),
    derived: derivedOf(
      (query) => withFreshCookie(apiUrl('/api/open/{shelf}/files/derived', { shelf }, query)),
      (query) => apiUrl('/api/shelves/{shelf}/files/derived', { shelf }, query),
      authorizedRequest,
    ),
    encryptedFolderOf: (file) => fetchEncryptedFolder(shelf, file.path),
  };
}

/**
 * The files one deletion took from the shelf. Their encrypted folder is the one they were stored in, as
 * the deletion's listing names it (`fetchDeletion`): it may have been moved or deleted since.
 */
export function deletedContent(shelf: string, deletionId: string, encryptedBy: EncryptedFolder | null): ContentSource {
  return {
    navigationUrl: (id, download) => withFreshCookie(apiUrl('/api/open/{shelf}/trash/{deletionId}/content', { shelf, deletionId }, contentQuery(id, download))),
    ...readsOf((id) => apiUrl('/api/shelves/{shelf}/trash/{deletionId}/content', { shelf, deletionId }, contentQuery(id, false)), authorizedRequest),
    derived: derivedOf(
      (query) => withFreshCookie(apiUrl('/api/open/{shelf}/trash/{deletionId}/derived', { shelf, deletionId }, query)),
      (query) => apiUrl('/api/shelves/{shelf}/trash/{deletionId}/derived', { shelf, deletionId }, query),
      authorizedRequest,
    ),
    encryptedFolderOf: () => Promise.resolve(encryptedBy),
  };
}

/**
 * What a share link reaches, read through the link with no token: a navigation and a fetch reach the same
 * address, which anyone who holds the link may. It never reaches an encrypted file.
 */
export function sharedContent(code: string): ContentSource {
  const contentUrl = (query: URLSearchParams) => apiUrl('/api/shares/{code}/content', { code }, query);
  const derivedUrl = (query: URLSearchParams) => apiUrl('/api/shares/{code}/derived', { code }, query);
  return {
    navigationUrl: (id, download) => Promise.resolve(contentUrl(contentQuery(id, download))),
    ...readsOf((id) => contentUrl(contentQuery(id, false)), publicRequest),
    derived: derivedOf((query) => Promise.resolve(derivedUrl(query)), derivedUrl, publicRequest),
    encryptedFolderOf: () => Promise.resolve(null),
  };
}

/**
 * `url`, once the session's cookie is renewed when it may be missing or about to run out, for a navigation
 * that carries it: the cookie lives exactly as long as the token it carries.
 */
async function withFreshCookie(url: string): Promise<string> {
  if (!(await hasFreshCookie())) throw new Error('The session has ended. Sign in again to open files.');
  return url;
}

/** The query naming a file's contents, and asking to save them rather than show them with `download`. */
function contentQuery(id: string, download: boolean): URLSearchParams {
  const query = new URLSearchParams({ id });
  if (download) query.set('download', 'true');
  return query;
}

/** How a source's bytes are asked for: with the session's token in the header, or with none. */
type BytesRequest = (url: string, init: RequestInit) => Promise<Response>;

/**
 * What plugins made, opened at `openUrl` with a query that names it and fetched at `fetchUrl` with the same,
 * asked for with `request`.
 */
function derivedOf(openUrl: (query: URLSearchParams) => Promise<string>, fetchUrl: (query: URLSearchParams) => string, request: BytesRequest): ContentSource['derived'] {
  return (id, kind) => {
    const fetched = fetchUrl(new URLSearchParams({ id, kind }));
    return {
      navigationUrl: (version) => openUrl(new URLSearchParams({ id, kind, v: version })),
      version: async (signal) => (await fetchBytes(request, fetched, { method: 'HEAD', signal })).headers.get('ETag') ?? '',
      read: async (signal) => (await fetchBytes(request, fetched, { signal })).blob(),
    };
  };
}

/** The reads of files served at `urlOf`, asked for with `request`. */
function readsOf(urlOf: (id: string) => string, request: BytesRequest): Pick<ContentSource, 'read' | 'readRange' | 'open'> {
  return {
    read: async (id, signal) => (await fetchBytes(request, urlOf(id), { signal })).blob(),
    readRange: async (id, start, end, signal) => {
      if (end <= start) return new Blob([]);
      const response = await request(urlOf(id), { ...UNCACHED, headers: { Range: `bytes=${start}-${end - 1}` }, signal });
      // The server answers that a range starts past the contents' end, as any range of an empty file does.
      if (response.status === 416) return new Blob([]);
      await throwIfFailed(response);
      const answered = await response.blob();
      return response.status === 206 ? answered : answered.slice(start, end);
    },
    open: async (id, signal) => {
      const response = await fetchBytes(request, urlOf(id), { signal });
      if (!response.body) throw new Error('The server sent no contents.');
      return response.body;
    },
  };
}

async function fetchBytes(request: BytesRequest, url: string, init: RequestInit): Promise<Response> {
  const response = await request(url, { ...UNCACHED, ...init });
  await throwIfFailed(response);
  return response;
}

/**
 * A file's stored bytes are asked for past the browser's cache, so that nothing the page reads is left there:
 * of an encrypted file, or of a plain one encrypted later. A cached part would also be handed on as the whole:
 * once contents are swapped at the same address, Chrome, asking whether a part it keeps still holds, takes
 * the same part of the new ones.
 */
const UNCACHED: RequestInit = { method: 'GET', cache: 'no-store' };

const authorizedRequest: BytesRequest = authorizedFetch;

const publicRequest: BytesRequest = (url, init) => fetch(url, init);
