// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ConnectPage } from './ConnectPage';
import { ThemeProvider } from '../ui';
import { saveTokens } from '../services/authService';
import { installFakeWebLocks } from '../test/fakeWebLocks';
import { button, shows } from '../test/dom';
import { inAnHour, json, stubServer } from '../test/fakeServer';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const REQUEST = '/oauth/authorize/requests/req-1';
const BACK_TO_APP = 'https://claude.ai/api/mcp/auth_callback?code=c&state=s';

const asked = {
  client: { clientId: 'client-7', registrationKind: 'Registered', clientName: 'Test agent' },
  redirectUri: 'https://claude.ai/api/mcp/auth_callback',
  scopes: [],
  expiresAt: inAnHour(),
};

function shelf(id: string, name: string, permission: string) {
  return { id, name, usedBytes: 0, reservedBytes: 0, fileCount: 0, createdAt: inAnHour(), permission, onReplica: false };
}

/** The choices one shelf's row offers, as their labels read. */
function choicesFor(shelfName: string): string[] {
  const group = document.body.querySelector(`[aria-label="What the app may do on ${shelfName}"]`);
  return Array.from(group?.querySelectorAll('button') ?? [], (each) => each.textContent!.trim());
}

function pick(shelfName: string, choice: string): void {
  const group = document.body.querySelector(`[aria-label="What the app may do on ${shelfName}"]`)!;
  const option = Array.from(group.querySelectorAll('button')).find((each) => each.textContent?.trim() === choice)!;
  act(() => option.click());
}

describe('the consent page', () => {
  let root: Root;
  let sent: string[];
  let bodies: Map<string, unknown>;
  let decided: (request: Request) => Response;
  let requested: () => Response;
  let wentTo: string[];

  async function open(search = '?request=req-1'): Promise<void> {
    bodies = new Map();
    sent = stubServer(async (request) => {
      const path = new URL(request.url).pathname;
      if (request.method === 'POST') bodies.set(path, await request.clone().json().catch(() => null));
      if (path === REQUEST) return requested();
      if (path.startsWith(`${REQUEST}/`)) return decided(request);
      if (path === '/api/shelves') return json([shelf('s-docs', 'docs', 'readWrite'), shelf('s-notes', 'notes', 'read')]);
      if (path === '/api/users/me') return json({ id: 'u', email: 'ada@example.com', displayName: 'Ada', roles: [] });
      return json({}, 404);
    });
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    await act(async () => root.render(
      <ThemeProvider>
        <QueryClientProvider client={client}>
          <MemoryRouter initialEntries={[`/connect${search}`]}>
            <ConnectPage />
          </MemoryRouter>
        </QueryClientProvider>
      </ThemeProvider>,
    ));
  }

  beforeEach(() => {
    localStorage.clear();
    installFakeWebLocks();
    saveTokens({ token: 't', expiresAt: inAnHour(), refreshToken: 'r' });
    decided = () => json({ redirectUri: BACK_TO_APP });
    requested = () => json(asked);
    wentTo = [];
    vi.spyOn(window.location, 'assign').mockImplementation((url) => {
      wentTo.push(String(url));
    });
    root = createRoot(document.body.appendChild(document.createElement('div')));
  });

  afterEach(() => {
    act(() => root.unmount());
    document.body.innerHTML = '';
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('shows what asks, as the app names itself, and where it sends the browser back to', async () => {
    await open();

    await shows('Test agent');
    expect(document.body.textContent).toContain('An app that calls itself Test agent asks to reach your shelves as you');
    await shows('ada@example.com');
    expect(document.body.textContent).toContain('claude.ai');
    // The host only: the rest of the address is the app's own business.
    expect(document.body.textContent).not.toContain('auth_callback');
    expect(document.body.textContent).toContain('client-7');
    expect(document.body.textContent).not.toContain('Known by');
    expect(sent).toContain(`GET ${REQUEST} Bearer t`);
  });

  it('shows the host an app known by its metadata document is known by, and an app with no name as just an app', async () => {
    requested = () => json({ ...asked, client: { clientId: 'https://agent.example/client.json', registrationKind: 'MetadataDocument', metadataDocumentHost: 'agent.example' } });
    await open();

    await shows('Known by');
    expect(document.body.textContent).toContain('agent.example');
    expect(document.body.textContent).toContain('An app asks to reach your shelves as you');
    expect(document.body.textContent).not.toContain('calls itself');
  });

  it('tells the user to start again from the app when the request has run out before the page opened', async () => {
    requested = () => json({ status: 404 }, 404);
    await open();

    await shows('This request to connect has run out or was already answered. Start again from the app.');
    expect(button('Approve')).toBeNull();
  });

  it('offers each shelf up to what the user may do there', async () => {
    await open();
    await shows('notes');

    expect(choicesFor('docs')).toEqual(['None', 'Read', 'Add only', 'Read and write']);
    expect(choicesFor('notes')).toEqual(['None', 'Read']);
  });

  it('approves only once a shelf is picked, with the shelves picked, then goes back to the app', async () => {
    await open();
    await shows('notes');
    expect(button('Approve')!.disabled).toBe(true);

    pick('docs', 'Add only');
    pick('notes', 'Read');
    pick('notes', 'None');
    await act(async () => button('Approve')!.click());

    await vi.waitFor(() => expect(wentTo).toEqual([BACK_TO_APP]));
    expect(bodies.get(`${REQUEST}/approve`)).toEqual({ shelves: [{ shelfId: 's-docs', permission: 'addOnly' }] });
  });

  it('says why the server refused an approval, and lets the user pick again', async () => {
    decided = () => json({ status: 403, detail: 'You can no longer reach one of the shelves you picked.' }, 403);
    await open();
    await shows('notes');

    pick('docs', 'Read');
    await act(async () => button('Approve')!.click());

    await shows('You can no longer reach one of the shelves you picked.');
    expect(wentTo).toEqual([]);
    expect(button('Approve')!.disabled).toBe(false);
  });

  it('denies, and goes back to the app told so', async () => {
    await open();
    await shows('notes');

    await act(async () => button('Deny')!.click());

    await vi.waitFor(() => expect(wentTo).toEqual([BACK_TO_APP]));
    expect(sent).toContain(`POST ${REQUEST}/deny Bearer t`);
  });

  it('tells the user to start again from the app when the request has run out or was answered', async () => {
    decided = () => json({}, 404);
    await open();
    await shows('notes');

    pick('docs', 'Read');
    await act(async () => button('Approve')!.click());

    await shows('This request to connect has run out or was already answered. Start again from the app.');
  });

  it('says a page opened without a request needs one', async () => {
    await open('');

    await shows('This page needs a request to connect. Start again from the app.');
  });
});
