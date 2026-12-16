// The app's top-level browser routes; a shelf's own are built in shelfPaths. The server writes
// RESET_PASSWORD into the links it emails, SHARE is where its share links point (ShareLinks.Route), and
// CONNECT is where it sends a browser to approve an app (ConnectionAuthorizationServer.ConsentPagePath),
// so none of them may change on its own.
export const ROUTES = {
  HOME: '/',
  LOGIN: '/login',
  FORGOT_PASSWORD: '/forgot-password',
  RESET_PASSWORD: '/reset-password',
  SETTINGS: '/settings',
  USERS: '/users',
  REPLICATION: '/replication',
  SHARE: '/s/:code',
  CONNECT: '/connect',
} as const;

/** The router state a page sends to the sign-in page with, to be brought back to once signed in. */
export interface SignInReturn {
  returnTo: string;
}

/**
 * Where the sign-in page goes once signed in: the page that sent the browser there, by router state (which no
 * link can set), when it is a path of this app; else home.
 */
export function afterSignIn(state: unknown): string {
  const returnTo = (state as Partial<SignInReturn> | null)?.returnTo;
  return typeof returnTo === 'string' && returnTo.startsWith('/') && !returnTo.startsWith('//') ? returnTo : ROUTES.HOME;
}
