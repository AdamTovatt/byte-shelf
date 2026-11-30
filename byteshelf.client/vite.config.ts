import { defineConfig } from 'vite';
import plugin from '@vitejs/plugin-react';
import svgr from 'vite-plugin-svgr';
import { env } from 'process';
import { sharedModules } from './build/sharedModules.ts';

const target = env.ASPNETCORE_URLS
  ? env.ASPNETCORE_URLS.split(';')[0].replace('localhost', '127.0.0.1')
  : 'http://127.0.0.1:5190';

const toServer = { target, secure: false };

/**
 * Whether the server answers the share link at `url` with its file, as it does a link that opens as the file
 * (or with why it cannot, such as a 409 while the file is encrypted): anything but 404. A link that opens as a
 * page, which the server has no web UI to send in development, and a code that names no link answer 404.
 */
async function servesFile(url: string): Promise<boolean> {
  const answer = await fetch(new URL(url, target), { method: 'HEAD' });
  return answer.status !== 404;
}

export default defineConfig({
  plugins: [svgr(), plugin(), sharedModules()],
  // Listens on localhost only; `npm run dev -- --host <address>` serves it elsewhere.
  server: {
    proxy: {
      '^/api/*': toServer,
      // What the server answers outside the API: MCP for agents, the text agents read first, and the
      // API explorer, so the dev port serves them as the server's own port does.
      '/mcp': toServer,
      '/llms.txt': toServer,
      '/swagger': toServer,
      // The plugins' web UI files.
      '/plugins': toServer,
      // Share links: a browser's navigation takes the app's share page, which Vite serves here as the server
      // does in production, unless the server answers the link with its file; anything else takes what the
      // server answers. Unlike production, a link that opens as the file but no longer works shows a browser
      // the page saying so, rather than the server's 404.
      '^/s/': {
        ...toServer,
        bypass: async (request) => (request.headers.accept?.includes('text/html') && !(await servesFile(request.url ?? '')) ? '/index.html' : undefined),
      },
    },
    // SpaProxyServerUrl in ByteShelf.Server.csproj names this port. It is the house dev port, the one
    // a dev subdomain's reverse proxy forwards to, so another app's dev server on it must stop first.
    port: 44903,
    strictPort: true,
    open: false,
    // Requests arrive through that proxy under its own host name. `true` turns off Vite's DNS-rebinding
    // check, because the proxied name differs per developer and the dev-server launcher sets no
    // variable naming it, so there is no name to list here. Listing it needs the launcher to pass it.
    allowedHosts: true,
  }
})
