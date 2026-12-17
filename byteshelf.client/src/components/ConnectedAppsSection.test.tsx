// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ConnectedAppsSection } from './ConnectedAppsSection';
import type { ConnectedApp } from '../services/connectionService';
import { saveTokens } from '../services/authService';
import { press, shows } from '../test/dom';
import { installFakeWebLocks } from '../test/fakeWebLocks';
import { inAnHour, json, stubServer } from '../test/fakeServer';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const agent: ConnectedApp = {
  id: 'c1',
  name: 'Test agent',
  clientId: 'client-7',
  approvedAt: '2026-11-02T00:00:00Z',
  lastUsedAt: '2026-11-03T00:00:00Z',
  shelves: [{ shelf: 'docs', permission: 'addOnly' }, { shelf: 'notes', permission: 'read' }],
};

describe('the connected apps in settings', () => {
  let root: Root;
  let apps: ConnectedApp[];
  let sent: string[];

  async function show(): Promise<void> {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    await act(async () => root.render(<QueryClientProvider client={client}><ConnectedAppsSection /></QueryClientProvider>));
  }

  beforeEach(() => {
    localStorage.clear();
    installFakeWebLocks();
    saveTokens({ token: 't', expiresAt: inAnHour(), refreshToken: 'r' });
    apps = [agent];
    sent = stubServer(async (request) => {
      if (request.method === 'DELETE') {
        apps = [];
        return new Response(null, { status: 204 });
      }
      return json(apps);
    });
    root = createRoot(document.body.appendChild(document.createElement('div')));
  });

  afterEach(() => {
    act(() => root.unmount());
    document.body.innerHTML = '';
    vi.unstubAllGlobals();
  });

  it('lists each app with the shelves it reaches and what it may do on each', async () => {
    await show();

    await shows('Test agent');
    expect(document.body.textContent).toContain('docs: Add only · notes: Read');
  });

  it('says so when none is connected', async () => {
    apps = [];
    await show();

    await shows('No apps are connected.');
  });

  it('disconnects one once confirmed, and lists it no more', async () => {
    await show();
    await shows('Test agent');

    await act(async () => document.body.querySelector<HTMLButtonElement>('button[aria-label="Disconnect Test agent"]')!.click());
    await shows('Disconnect Test agent?');
    await press('Disconnect');

    await shows('No apps are connected.');
    expect(sent).toContain('DELETE /api/users/me/connections/c1 Bearer t');
  });
});
