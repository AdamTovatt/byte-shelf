/** How the dev server asks the server about a share link: a `fetch` of it. */
type Ask = (url: URL, init: { method: 'HEAD' }) => Promise<{ status: number }>;

/**
 * The dev proxy's `bypass` for share links, `/s/{code}`, to the server at `target`: a browser's navigation takes
 * the app's share page (`/index.html`), which Vite serves as the server does in production, unless the server
 * answers the link with its file; anything else takes what the server answers.
 *
 * The server answers a link that opens as the file with it, or with why it cannot (a 409 while the file is
 * encrypted): anything but 404. A link that opens as a page, which the server has no web UI to send in
 * development, and a code that names no link answer 404. Unlike production, a link that opens as the file but no
 * longer works shows a browser the page saying so, rather than the server's 404. A server that cannot be asked,
 * as while it is down or behind a certificate `fetch` does not trust, gets the page too, which says what it can
 * read, rather than a failed request.
 */
export function shareLinkBypass(target: string, ask: Ask = fetch) {
  async function servesFile(url: string): Promise<boolean> {
    try {
      return (await ask(new URL(url, target), { method: 'HEAD' })).status !== 404;
    } catch {
      return false;
    }
  }

  return async (request: { url?: string; headers: { accept?: string } }): Promise<string | undefined> => (
    request.headers.accept?.includes('text/html') && !(await servesFile(request.url ?? '')) ? '/index.html' : undefined
  );
}
