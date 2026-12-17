import { ApiError, apiClient, authorizedFetch, throwIfFailed, unwrapNoContentResponse, unwrapResponse } from './apiClient';
import type { ShelfPermission } from './accessService';
import type { components } from '../types/api';

export type ConnectedApp = components['schemas']['ConnectedApp'];

/** The apps the signed-in user has connected (MCP clients that signed in through OAuth), and what each reaches. */
export function fetchConnectedApps(): Promise<ConnectedApp[]> {
  return unwrapResponse(apiClient.GET('/api/users/me/connections'));
}

/** Ends one of the signed-in user's connections: its tokens stop working at once, and the links it made go. */
export function endConnection(connectionId: string): Promise<void> {
  return unwrapNoContentResponse(apiClient.DELETE('/api/users/me/connections/{connectionId}', { params: { path: { connectionId } } }));
}

/**
 * An app's request to connect, as the OAuth server keeps it until the user decides (EasyReasy.Auth's
 * OAuthAuthorizationRequestDetails). Its consent endpoints are outside the API description, so these
 * types are written out here, and the server's ConnectionFlowTests holds them to what it answers.
 */
export interface ConnectionRequest {
  client: {
    clientId: string;
    /** What the app calls itself: its own claim, never proof of who it is. Left out when it gave none. */
    clientName?: string;
    /** For an app known by a client ID metadata document, the host that document came from; left out for any other. */
    metadataDocumentHost?: string;
  };
  /** Where the browser goes once the user decides. */
  redirectUri: string;
  expiresAt: string;
}

/** One shelf picked for an app, and the most it may do there. */
export interface ConnectionShelfChoice {
  shelfId: string;
  permission: ShelfPermission;
}

const requestPath = (requestId: string) => `/oauth/authorize/requests/${encodeURIComponent(requestId)}`;

export async function fetchConnectionRequest(requestId: string): Promise<ConnectionRequest> {
  const response = await authorizedFetch(requestPath(requestId), { method: 'GET' });
  await throwUnlessDecidable(response);
  return (await response.json()) as ConnectionRequest;
}

/** Approves the request for the shelves picked; answers where to send the browser, back to the app with its code. */
export async function approveConnectionRequest(requestId: string, shelves: ConnectionShelfChoice[]): Promise<string> {
  const response = await authorizedFetch(`${requestPath(requestId)}/approve`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ shelves }),
  });
  await throwUnlessDecidable(response);
  return redirectOf(response);
}

/** Denies the request; answers where to send the browser, back to the app told it was denied. */
export async function denyConnectionRequest(requestId: string): Promise<string> {
  const response = await authorizedFetch(`${requestPath(requestId)}/deny`, { method: 'POST' });
  await throwUnlessDecidable(response);
  return redirectOf(response);
}

async function redirectOf(response: Response): Promise<string> {
  return ((await response.json()) as { redirectUri: string }).redirectUri;
}

/**
 * A request not found has run out or was already answered, here or in another tab: the app has to ask again.
 * Any other refusal says why in its own words, such as the server's when it refused an approval.
 */
async function throwUnlessDecidable(response: Response): Promise<void> {
  if (response.status === 404) {
    throw new ApiError('This request to connect has run out or was already answered. Start again from the app.', 404, null);
  }
  await throwIfFailed(response);
}
