import { apiClient, unwrapNoContentResponse, unwrapResponse } from './apiClient';
import type { components } from '../types/api';

export type ShareLinkListing = components['schemas']['ShareLinkListing'];
export type UploadLinkListing = components['schemas']['UploadLinkListing'];
/** A link as listed, told apart by its `kind`. */
export type ShelfLink = ShareLinkListing | UploadLinkListing;
export type ShareLink = components['schemas']['ShareLink'];
export type ShareOpens = components['schemas']['ShareOpens'];

/** The shelf's share and upload links that have not run out: the caller's own, or every one when it may write there. */
export function fetchLinks(shelf: string): Promise<ShelfLink[]> {
  return unwrapResponse(apiClient.GET('/api/shelves/{shelf}/links', { params: { path: { shelf } } }));
}

/** What a share link is made with: how it opens (a file's contents unless `page`; a folder's is always a page) and how long it works. */
export interface ShareLinkOptions {
  opens?: ShareOpens;
  /** The server's 24 hours when left out. */
  expiresInMinutes?: number;
}

/**
 * A link to the file or folder `id` names that works without signing in until it runs out or is
 * revoked. `url` is relative to the server's address.
 */
export function createShareLink(shelf: string, id: string, options: ShareLinkOptions = {}): Promise<ShareLink> {
  return unwrapResponse(apiClient.POST('/api/shelves/{shelf}/share-link', { params: { path: { shelf }, query: { id, ...options } } }));
}

/** Ends a link: nothing more is served through it. */
export function revokeLink(shelf: string, linkId: string): Promise<void> {
  return unwrapNoContentResponse(apiClient.DELETE('/api/shelves/{shelf}/links/{linkId}', { params: { path: { shelf, linkId } } }));
}
