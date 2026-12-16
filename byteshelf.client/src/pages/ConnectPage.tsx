import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Button, Spinner, getErrorMessage } from '../ui';
import { AuthLayout } from '../components/layout/AuthLayout';
import { Notice } from '../components/Notice';
import { ShelfAccessRows, type ShelfAccessRow } from '../components/ShelfAccessRows';
import { useShelves } from '../hooks/useShelfQueries';
import { useCurrentUser } from '../hooks/useUserQueries';
import { KEY_CHOICES, NO_ACCESS, permissionWithin } from '../lib/access';
import { queryKeys } from '../lib/queryKeys';
import type { ShelfPermission } from '../services/accessService';
import {
  approveConnectionRequest,
  denyConnectionRequest,
  fetchConnectionRequest,
  type ConnectionRequest,
} from '../services/connectionService';
import type { ShelfInfo } from '../services/shelfService';

/**
 * Where the server sends a signed-in user's browser to approve an app that asks to connect (an MCP client signing
 * in through OAuth), with `?request=<id>`; App sends one not yet signed in through the sign-in page and back. The
 * user sees what asks, picks the shelves it may reach and the most it may do on each, up to what they may do
 * themselves, and approves or denies; either way the browser goes back to the app.
 */
export function ConnectPage() {
  const [params] = useSearchParams();
  const requestId = params.get('request');

  return (
    <AuthLayout title="Connect an app">
      {requestId
        ? <ConnectionRequestForm requestId={requestId} />
        : <Notice variant="danger">This page needs a request to connect. Start again from the app.</Notice>}
    </AuthLayout>
  );
}

function ConnectionRequestForm({ requestId }: { requestId: string }) {
  // Not retried: a request that has run out or was answered stays so.
  const request = useQuery({ queryKey: queryKeys.connections.request(requestId), queryFn: () => fetchConnectionRequest(requestId), retry: false, staleTime: Infinity });
  const shelves = useShelves();

  if (request.error) return <Notice variant="danger">{getErrorMessage(request.error, 'Could not load the request to connect')}</Notice>;
  if (shelves.error) return <Notice variant="danger">{getErrorMessage(shelves.error, 'Could not load your shelves')}</Notice>;
  if (!request.data || !shelves.data) return <Spinner />;
  return <Decision requestId={requestId} request={request.data} shelves={shelves.data} />;
}

function Decision({ requestId, request, shelves }: { requestId: string; request: ConnectionRequest; shelves: ShelfInfo[] }) {
  const user = useCurrentUser();
  // By shelf name, as the rows tell which shelf was set.
  const [picked, setPicked] = useState<Record<string, ShelfPermission>>({});
  const [deciding, setDeciding] = useState<'approve' | 'deny' | null>(null);
  const [error, setError] = useState<string | null>(null);

  const rows: ShelfAccessRow<ShelfPermission>[] = shelves.map((shelf) => ({
    shelf: shelf.name,
    value: picked[shelf.name] ?? NO_ACCESS,
    options: KEY_CHOICES.filter((choice) => choice.value === NO_ACCESS || permissionWithin(choice.value, shelf.permission)),
  }));
  const choices = shelves.filter((shelf) => picked[shelf.name]).map((shelf) => ({ shelfId: shelf.id, permission: picked[shelf.name] }));

  async function decide(which: 'approve' | 'deny'): Promise<void> {
    setDeciding(which);
    setError(null);
    try {
      // One decision per click: a second would find the request answered.
      const redirect = which === 'approve' ? await approveConnectionRequest(requestId, choices) : await denyConnectionRequest(requestId);
      window.location.assign(redirect);
    } catch (caught) {
      setError(getErrorMessage(caught, which === 'approve' ? 'Could not approve the app' : 'Could not deny the app'));
      setDeciding(null);
    }
  }

  const name = request.client.clientName;
  return (
    <div className="flex flex-col gap-6">
      <div className="space-y-3">
        <p className="text-body-md text-fg">
          {name ? <>An app that calls itself <strong>{name}</strong></> : 'An app'} asks to reach your shelves as you
          {user.data ? <> (<strong>{user.data.email}</strong>)</> : null}.
        </p>
        <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-body-sm">
          {request.client.metadataDocumentHost && (
            <>
              <dt className="text-muted">Known by</dt>
              <dd className="min-w-0 break-all text-fg">{request.client.metadataDocumentHost}</dd>
            </>
          )}
          <dt className="text-muted">Sends you back to</dt>
          <dd className="min-w-0 break-all text-fg">{hostOf(request.redirectUri)}</dd>
          <dt className="text-muted">App ID</dt>
          <dd className="min-w-0 break-all font-mono text-fg">{request.client.clientId}</dd>
        </dl>
        <p className="text-body-sm text-muted">Approve only an app you started connecting yourself. Its name is its own claim.</p>
      </div>

      <div className="space-y-2">
        <p className="text-body-md text-fg">Pick the shelves it may reach, and what it may do on each.</p>
        {rows.length === 0
          ? <p className="text-body-md text-muted">You reach no shelves, so there is nothing to give it.</p>
          : (
            <ShelfAccessRows
              rows={rows}
              onSet={async (shelf, permission) => setPicked((current) => ({ ...current, [shelf]: permission }))}
              onRemove={async (shelf) => setPicked((current) => withoutKey(current, shelf))}
              failure={(shelf) => `Could not pick ${shelf}`}
              ariaLabel={(shelf) => `What the app may do on ${shelf}`}
            />
          )}
      </div>

      {error && <Notice variant="danger">{error}</Notice>}

      <div className="flex flex-wrap justify-end gap-3">
        <Button variant="secondary" onClick={() => void decide('deny')} loading={deciding === 'deny'} disabled={deciding !== null}>
          Deny
        </Button>
        <Button variant="main" onClick={() => void decide('approve')} loading={deciding === 'approve'} disabled={deciding !== null || choices.length === 0}>
          Approve
        </Button>
      </div>
    </div>
  );
}

function hostOf(uri: string): string {
  try {
    return new URL(uri).host || uri;
  } catch {
    return uri;
  }
}

function withoutKey<T>(record: Record<string, T>, key: string): Record<string, T> {
  const rest = { ...record };
  delete rest[key];
  return rest;
}
