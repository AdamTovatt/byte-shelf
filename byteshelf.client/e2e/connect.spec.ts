import { createHash, randomBytes } from 'node:crypto';
import { expect, test } from '@playwright/test';
import { ADMIN_EMAIL, ADMIN_PASSWORD } from './e2eConfig';

// The consent page, the one part of connecting an MCP client through OAuth that only a browser shows: the app
// sends its user's browser to the server, which sends it to sign in, then back to the page to pick shelves and
// approve, then back to the app with its code. The rest of the flow is the server's tests'.

/** Where the app is told to send the browser back to: nothing listens there, the test catches the request. */
const BACK_TO_APP = 'http://127.0.0.1:9/callback';

function base64Url(bytes: Buffer): string {
  return bytes.toString('base64url');
}

test('an app is approved on the consent page, gets its code, and reaches the shelf picked', async ({ browser, request }) => {
  const signedIn = await request.post('/api/auth/login', { data: { username: ADMIN_EMAIL, password: ADMIN_PASSWORD } });
  const session = { Authorization: `Bearer ${(await signedIn.json()).token}` };
  expect((await request.post('/api/shelves', { headers: session, data: { name: 'agent-files' } })).ok()).toBe(true);

  // As an MCP client finds the server and registers.
  const resource = (await (await request.get('/.well-known/oauth-protected-resource/mcp')).json()).resource as string;
  const registered = await request.post('/oauth/register', {
    data: { client_name: 'E2E agent', redirect_uris: [BACK_TO_APP], token_endpoint_auth_method: 'none', grant_types: ['authorization_code', 'refresh_token'], response_types: ['code'] },
  });
  const clientId = (await registered.json()).client_id as string;
  const verifier = base64Url(randomBytes(32));
  const authorize = new URLSearchParams({
    response_type: 'code',
    client_id: clientId,
    redirect_uri: BACK_TO_APP,
    code_challenge: base64Url(createHash('sha256').update(verifier).digest()),
    code_challenge_method: 'S256',
    state: 'e2e-state',
    resource,
  });

  const context = await browser.newContext();
  const page = await context.newPage();
  const backToApp = new Promise<URL>((resolve) => {
    void page.route(`${BACK_TO_APP}**`, async (route) => {
      resolve(new URL(route.request().url()));
      await route.fulfill({ body: 'connected' });
    });
  });

  await page.goto(`/oauth/authorize?${authorize}`);
  await expect(page).toHaveURL(/\/login$/);
  await page.getByLabel('Email').fill(ADMIN_EMAIL);
  await page.getByLabel('Password').fill(ADMIN_PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();

  await expect(page).toHaveURL(/\/connect\?request=/);
  await expect(page.getByText('An app that calls itself E2E agent asks to reach your shelves as you')).toBeVisible();
  await expect(page.getByText('127.0.0.1:9')).toBeVisible();
  const approve = page.getByRole('button', { name: 'Approve' });
  await expect(approve).toBeDisabled();
  await page.getByLabel('What the app may do on agent-files').getByRole('button', { name: 'Read', exact: true }).click();
  await approve.click();

  const back = await backToApp;
  expect(back.searchParams.get('state')).toBe('e2e-state');
  const tokens = await request.post('/oauth/token', {
    form: { grant_type: 'authorization_code', code: back.searchParams.get('code')!, redirect_uri: BACK_TO_APP, client_id: clientId, code_verifier: verifier, resource },
  });
  expect(tokens.ok()).toBe(true);
  const reached = await request.get('/api/shelves', { headers: { Authorization: `Bearer ${(await tokens.json()).access_token}` } });
  expect((await reached.json()).map((shelf: { name: string; permission: string }) => [shelf.name, shelf.permission])).toEqual([['agent-files', 'read']]);

  // The app is then the user's to see.
  await page.goto('/settings');
  await expect(page.getByText('E2E agent')).toBeVisible();
  await expect(page.getByText('agent-files: Read')).toBeVisible();
  await context.close();
});
