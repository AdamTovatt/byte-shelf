// What a share link's page reads, through /api/shares/{code} alone and with no token: whoever holds the link
// reads what it shares, as its maker may.

import { publicClient, unwrapResponse } from './apiClient';
import type { components } from '../types/api';
import type { ContentSource } from './contentService';
import { fileReading, type Decryption, type ReadableFile } from './fileReading';
import type { ViewedFile } from './shelfService';

export type Share = components['schemas']['Share'];
export type SharedFile = components['schemas']['SharedFile'];
export type SharedFolder = components['schemas']['SharedFolder'];
export type SharedFolderListing = components['schemas']['SharedFolderListing'];
export type PluginModule = components['schemas']['PluginModule'];
export type SharedFileDocuments = components['schemas']['SharedFileDocuments'];

/** What the link shares: a file, with its record, or a folder, by name. */
export function fetchShare(code: string): Promise<Share> {
  return unwrapResponse(publicClient.GET('/api/shares/{code}', { params: { path: { code } } }));
}

/** A folder link's folder at `path` below the shared folder (`/` for the shared folder itself). */
export function fetchSharedFolder(code: string, path: string): Promise<SharedFolderListing> {
  return unwrapResponse(publicClient.GET('/api/shares/{code}/entries', { params: { path: { code }, query: { path } } }));
}

/** What plugins found in the contents of the file `id` the link reaches: each one's document about them, by plugin id. */
export function fetchSharedDocuments(code: string, id: string): Promise<SharedFileDocuments> {
  return unwrapResponse(publicClient.GET('/api/shares/{code}/documents', { params: { path: { code }, query: { id } } }));
}

/** The plugins' parts in the web UI, for the page's viewers: where each one's module and stylesheet are. */
export async function fetchSharedPlugins(code: string): Promise<PluginModule[]> {
  return (await unwrapResponse(publicClient.GET('/api/shares/{code}/plugins', { params: { path: { code } } }))).plugins;
}

/** A shared file as the viewers take it, with its path below what the link shares: a link never reaches an encrypted file. */
export function asViewedFile(file: SharedFile): ViewedFile {
  return { ...file, encrypted: false };
}

/** A link reaches no encrypted file, so nothing it reads is ever decrypted, nor a password asked for. */
const NO_DECRYPTION: Decryption = { read: () => Promise.resolve(null), unlock: () => Promise.resolve(null) };

/** A shared file and what reads it, from `source`, the link's (`sharedContent`). */
export function sharedReadable(file: SharedFile, source: ContentSource): ReadableFile {
  return { file: asViewedFile(file), reading: fileReading(source, NO_DECRYPTION) };
}
