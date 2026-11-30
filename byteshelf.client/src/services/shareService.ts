// What a share link's page reads, through /api/shares/{code} alone and with no token: whoever holds the link
// reads what it shares, as its maker may.

import { publicClient, unwrapResponse } from './apiClient';
import type { components } from '../types/api';
import type { ContentSource } from './contentService';
import { fileReading, type Decryption, type ReadableFile } from './fileReading';
import type { ShelfFile } from './shelfService';

export type Share = components['schemas']['Share'];
export type SharedFile = components['schemas']['SharedFile'];
export type SharedFolder = components['schemas']['SharedFolder'];
export type SharedFolderListing = components['schemas']['SharedFolderListing'];
export type PluginModule = components['schemas']['PluginModule'];

/** What the link shares: a file, with its record, or a folder, by name. */
export function fetchShare(code: string): Promise<Share> {
  return unwrapResponse(publicClient.GET('/api/shares/{code}', { params: { path: { code } } }));
}

/** A folder link's folder at `path` below the shared folder (`/` for the shared folder itself). */
export function fetchSharedFolder(code: string, path: string): Promise<SharedFolderListing> {
  return unwrapResponse(publicClient.GET('/api/shares/{code}/entries', { params: { path: { code }, query: { path } } }));
}

/** The plugins' parts in the web UI, for the page's viewers: where each one's module and stylesheet are. */
export async function fetchSharedPlugins(code: string): Promise<PluginModule[]> {
  return (await unwrapResponse(publicClient.GET('/api/shares/{code}/plugins', { params: { path: { code } } }))).plugins;
}

/**
 * A shared file as the viewers take a shelf's file. A link never reaches an encrypted file, and its page
 * shows no shelf, folder or description, so those are left empty; its path is below what the link shares.
 * The empty ids are read by nothing the page uses (the preview, thumbnails, saving). The viewers take a
 * `ShelfFile` because the plugin API hands one to plugins, so a narrower type for them is a change to the
 * plugins' contract, not this page's.
 */
export function asShelfFile(file: SharedFile): ShelfFile {
  return {
    ...file,
    shelfId: '',
    directoryId: '',
    createdAt: file.updatedAt,
    description: null,
    encrypted: false,
    pluginFields: null,
  };
}

/** A link reaches no encrypted file, so nothing it reads is ever decrypted, nor a password asked for. */
const NO_DECRYPTION: Decryption = { read: () => Promise.resolve(null), unlock: () => Promise.resolve(null) };

/** A shared file and what reads it, from `source`, the link's (`sharedContent`). */
export function sharedReadable(file: SharedFile, source: ContentSource): ReadableFile {
  return { file: asShelfFile(file), reading: fileReading(source, NO_DECRYPTION) };
}
