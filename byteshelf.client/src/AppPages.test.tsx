// @vitest-environment happy-dom
import { act, useEffect, type ReactNode } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import App from './App';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

function Children({ children }: { children: ReactNode }) {
  return children;
}

const auth = vi.hoisted(() => ({ isAuthenticated: true }));
vi.mock('./contexts/AuthContext', () => ({ AuthProvider: Children, useAuth: () => auth }));
vi.mock('./components/layout/AppShell', () => ({ AppShell: ({ children }: { children: ReactNode }) => <div data-app-shell>{children}</div> }));
vi.mock('./pages/SharePage', () => ({ SharePage: () => <p>the share page</p> }));
vi.mock('./components/NewVersionBanner', () => ({ NewVersionBanner: () => null }));
vi.mock('./components/StartupToast', () => ({ StartupToast: () => null }));
vi.mock('./hooks/useInvalidationStream', () => ({ useInvalidationStream: () => undefined }));
vi.mock('./hooks/usePluginHost', () => ({ useLoadPlugins: () => undefined }));
vi.mock('./pages/ShelvesPage', () => ({ ShelvesPage: () => <p>the shelves</p> }));
vi.mock('./pages/ShelfPage', () => ({
  ShelfPage: () => {
    useEffect(() => () => { throw new Error('It failed as it went.'); }, []);
    return <Link to="/">Shelves</Link>;
  },
}));

let root: Root;
let container: HTMLDivElement;

beforeEach(() => {
  auth.isAuthenticated = true;
  vi.spyOn(console, 'error').mockImplementation(() => undefined);
  history.replaceState(null, '', '/shelves/docs');
  container = document.body.appendChild(document.createElement('div'));
  root = createRoot(container);
});

afterEach(() => {
  act(() => root.unmount());
  document.body.innerHTML = '';
  vi.restoreAllMocks();
});

it('goes on to the next page as what a plugin drew in the last one throws as it goes', async () => {
  await act(async () => root.render(<QueryClientProvider client={new QueryClient()}><App /></QueryClientProvider>));
  await act(async () => container.querySelector('a')!.click());

  expect(container.textContent).toContain('the shelves');
});

it.each([true, false])('shows a share link\'s page as it is, outside the signed-in app, signed in or not: %s', async (signedIn) => {
  auth.isAuthenticated = signedIn;
  history.replaceState(null, '', '/s/Code12345678');

  await act(async () => root.render(<QueryClientProvider client={new QueryClient()}><App /></QueryClientProvider>));

  expect(container.textContent).toBe('the share page');
  expect(container.querySelector('[data-app-shell]')).toBeNull();
  expect(window.location.pathname).toBe('/s/Code12345678');
});
