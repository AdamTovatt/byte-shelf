import { apiClient, isNotFound, unwrapNoContentResponse, unwrapResponse } from './apiClient';
import type { components } from '../types/api';
import type { SearchCriteria } from '../lib/searchFilters';
import type { FileReaction, GivenReaction } from '../lib/reactions';

export type ShelfInfo = components['schemas']['ShelfInfo'];
export type DirectoryListing = components['schemas']['DirectoryListing'];
export type DirectoryTree = components['schemas']['DirectoryTree'];
export type ShelfFile = components['schemas']['ShelfFile'];

/**
 * A file as a viewer is given it, wherever it is shown from: a shelf's file, one a deletion took, or one a
 * share link reaches, whose page names no shelf or folder. Its path is from the root of what it is shown
 * from. A shelf's file is one.
 */
export type ViewedFile = Pick<ShelfFile, 'id' | 'name' | 'path' | 'contentType' | 'sizeBytes' | 'sha256' | 'updatedAt' | 'encrypted' | 'derived'>;

/** The kinds of files plugins make from a file's contents. */
export type DerivedKind = keyof NonNullable<ShelfFile['derived']>;
export type ShelfDirectory = components['schemas']['ShelfDirectory'];
export type ListedDirectory = components['schemas']['ListedDirectory'];
export type TrashEntry = components['schemas']['TrashEntry'];
export type DeletionTree = components['schemas']['DeletionTree'];
export type FileSearchResults = components['schemas']['FileSearchResults'];
export type DuplicateSearchResults = components['schemas']['DuplicateSearchResults'];
export type DuplicateGroup = components['schemas']['DuplicateGroup'];
export type FileMetadata = components['schemas']['FileMetadata'];
export type PluginFileDetails = components['schemas']['PluginFileDetails'];
export type PluginFieldValue = components['schemas']['PluginFieldValue'];

/**
 * A directory or a file in a listing, as the shelf page and its dialogs act on it. A directory
 * carries the size and count of the files under it, and how many of them are encrypted, as its
 * listing gives them.
 */
export type Entry =
  | { kind: 'directory'; value: ShelfDirectory; sizeBytes: number; fileCount: number; encryptedFileCount: number }
  | { kind: 'file'; value: ShelfFile };

/** A listed directory as an entry. */
export function directoryEntry(listed: ListedDirectory): Entry {
  const { directory, sizeBytes, fileCount, encryptedFileCount } = listed;
  return { kind: 'directory', value: directory, sizeBytes, fileCount, encryptedFileCount };
}

/** What several entries are called in a title or a toast: the one's name, or how many there are. */
export function nameOrCount(entries: readonly Entry[]): string {
  return entries.length === 1 ? entries[0].value.name : `${entries.length} items`;
}

/** An entry's size: a file's own, or a directory's with everything under it. */
export function entrySizeBytes(entry: Entry): number {
  return entry.kind === 'file' ? entry.value.sizeBytes : entry.sizeBytes;
}

function shelfPath(shelf: string) {
  return { path: { shelf } };
}

export function fetchShelves(): Promise<ShelfInfo[]> {
  return unwrapResponse(apiClient.GET('/api/shelves'));
}

export function fetchShelf(shelf: string): Promise<ShelfInfo> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}', { params: shelfPath(shelf) }));
}

export function createShelf(name: string, quotaBytes: number | null): Promise<ShelfInfo> {
  return unwrapResponse(apiClient.POST('/api/shelves', { body: { name, quotaBytes } }));
}

export function updateShelf(shelf: string, name: string, quotaBytes: number | null): Promise<ShelfInfo> {
  return unwrapResponse(apiClient.PUT('/api/shelves/{shelf}', { params: shelfPath(shelf), body: { name, quotaBytes } }));
}

export function deleteShelf(shelf: string): Promise<void> {
  return unwrapNoContentResponse(apiClient.DELETE('/api/shelves/{shelf}', { params: shelfPath(shelf) }));
}

export function fetchListing(shelf: string, path: string): Promise<DirectoryListing> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}/entries', { params: { ...shelfPath(shelf), query: { path } } }));
}

/** A page of every folder and file under the folder at `path`, at any depth: the first, or the one after the cursor `after`. */
export function fetchTree(shelf: string, path: string, { after, limit, signal }: { after?: string; limit?: number; signal?: AbortSignal } = {}): Promise<DirectoryTree> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}/tree', { params: { ...shelfPath(shelf), query: { under: path, limit, after } }, signal }));
}

/** Fails unless `directory` is still the folder at its path: not moved, renamed or deleted since it was read. */
export async function requireDirectoryAt(shelf: string, directory: ShelfDirectory, signal?: AbortSignal): Promise<void> {
  const page = await fetchTree(shelf, directory.path, { limit: 1, signal });
  if (page.directory.id !== directory.id) throw new Error(`${directory.name} is no longer where it was.`);
}

export function createDirectory(shelf: string, path: string): Promise<ShelfDirectory> {
  return unwrapResponse(apiClient.POST('/api/shelves/{shelf}/directories', { params: shelfPath(shelf), body: { path } }));
}

export function moveFile(shelf: string, id: string, toPath: string): Promise<ShelfFile> {
  return unwrapResponse(apiClient.POST('/api/shelves/{shelf}/files/move', { params: { ...shelfPath(shelf), query: { id } }, body: { toPath } }));
}

export function moveDirectory(shelf: string, id: string, toPath: string): Promise<ShelfDirectory> {
  return unwrapResponse(apiClient.POST('/api/shelves/{shelf}/directories/move', { params: { ...shelfPath(shelf), query: { id } }, body: { toPath } }));
}

/** A live file's record. */
export function fetchFile(shelf: string, id: string): Promise<ShelfFile> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}/files', { params: { ...shelfPath(shelf), query: { id } } }));
}

/** The record of the live file at `path`; null for none. */
export async function fetchFileAt(shelf: string, path: string, signal?: AbortSignal): Promise<ShelfFile | null> {
  try {
    return await unwrapResponse(apiClient.GET('/api/shelves/{shelf}/files', { params: { ...shelfPath(shelf), query: { path } }, signal }));
  } catch (caught) {
    if (isNotFound(caught)) return null;
    throw caught;
  }
}

/** What the server read from a file's contents; `readAt` is null until it has, and for good when `readable` is false (an encrypted file, or a type it does not read). */
export function fetchFileMetadata(shelf: string, id: string): Promise<FileMetadata> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}/files/metadata', { params: { ...shelfPath(shelf), query: { id } } }));
}

/**
 * Writes a plugin's document about a file over the version `expectedVersion`, null for the first, and removes
 * it for a null `document`; refused with 409 when another version is there.
 */
export function setPluginDocument(
  shelf: string,
  id: string,
  plugin: string,
  document: Record<string, unknown> | null,
  expectedVersion: number | null,
): Promise<PluginFileDetails> {
  return unwrapResponse(apiClient.PUT('/api/shelves/{shelf}/files/plugin-metadata', {
    params: { ...shelfPath(shelf), query: { id, plugin } },
    body: { document, expectedVersion },
  }));
}

/** Sets a file's description; null or blank removes it. */
export function setDescription(shelf: string, id: string, description: string | null): Promise<ShelfFile> {
  return unwrapResponse(apiClient.PUT('/api/shelves/{shelf}/files/description', { params: { ...shelfPath(shelf), query: { id } }, body: { description } }));
}

/**
 * Gives the file at `path` the caller's `reaction`, or takes it back when `given` is false, and answers the file
 * with its reactions then; reading the shelf is enough. Giving one already given, or taking back one never
 * given, changes nothing.
 */
export async function setReaction(shelf: string, path: string, reaction: FileReaction, given: boolean): Promise<ShelfFile> {
  const [result] = await unwrapResponse(apiClient.PUT('/api/shelves/{shelf}/files/reactions', { params: shelfPath(shelf), body: { paths: [path], reaction, given } }));
  if (result.error) throw new Error(result.error.message);
  return result.file!;
}

/** Every reaction to a file: who gave each, by kind, then oldest first. */
export function fetchReactions(shelf: string, id: string): Promise<GivenReaction[]> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}/files/reactions', { params: { ...shelfPath(shelf), query: { id } } }));
}

/** The query a search sends for `criteria` under `under`, from the page after the cursor `after`. */
function searchQuery(under: string, criteria: SearchCriteria, after: string | undefined) {
  const { text, hasDescription, reaction, myReaction } = criteria;
  return { under, text: text || undefined, hasDescription, reaction, myReaction, after };
}

/** A page of the live files under `under` that meet `criteria`, by path: the first, or the one after the cursor `after`. */
export function searchFiles(shelf: string, under: string, criteria: SearchCriteria, after?: string): Promise<FileSearchResults> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}/search', { params: { ...shelfPath(shelf), query: searchQuery(under, criteria, after) } }));
}

/**
 * A page of the groups of plain files under `under` with the same contents, most repeated bytes
 * first: the first, or the one after the cursor `after`. Only files that meet `criteria` count.
 */
export function findDuplicates(shelf: string, under: string, criteria: SearchCriteria, after?: string): Promise<DuplicateSearchResults> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}/duplicates', { params: { ...shelfPath(shelf), query: searchQuery(under, criteria, after) } }));
}

export function deleteFile(shelf: string, id: string): Promise<TrashEntry> {
  return unwrapResponse(apiClient.DELETE('/api/shelves/{shelf}/files', { params: { ...shelfPath(shelf), query: { id } } }));
}

export function deleteDirectory(shelf: string, id: string): Promise<TrashEntry> {
  return unwrapResponse(apiClient.DELETE('/api/shelves/{shelf}/directories', { params: { ...shelfPath(shelf), query: { id } } }));
}

export function fetchTrash(shelf: string): Promise<TrashEntry[]> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}/trash', { params: shelfPath(shelf) }));
}

/**
 * What a deletion took and the encrypted folder its files were in, with the first page of it: all of
 * a file deletion, the one file.
 */
export function fetchDeletion(shelf: string, deletionId: string): Promise<DeletionTree> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}/trash/{deletionId}/tree', { params: { path: { shelf, deletionId }, query: { limit: 1 } } }));
}

export function restoreDeletion(shelf: string, deletionId: string): Promise<void> {
  return unwrapNoContentResponse(apiClient.POST('/api/shelves/{shelf}/trash/{deletionId}/restore', { params: { path: { shelf, deletionId } } }));
}

export function emptyTrash(shelf: string): Promise<void> {
  return unwrapNoContentResponse(apiClient.DELETE('/api/shelves/{shelf}/trash', { params: shelfPath(shelf) }));
}
