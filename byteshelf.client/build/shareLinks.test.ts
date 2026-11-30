import { describe, expect, it } from 'vitest';
import { shareLinkBypass } from './shareLinks';

const TARGET = 'http://127.0.0.1:5190';
const PAGE = { url: '/s/Code12345678', headers: { accept: 'text/html,application/xhtml+xml' } };

describe('the dev server\'s share links', () => {
  it('give a browser the app\'s page for a link the server has no file for', async () => {
    const asked: string[] = [];
    const bypass = shareLinkBypass(TARGET, async (url, { method }) => {
      asked.push(`${method} ${url.href}`);
      return { status: 404 };
    });

    expect(await bypass(PAGE)).toBe('/index.html');
    expect(asked).toEqual(['HEAD http://127.0.0.1:5190/s/Code12345678']);
  });

  it.each([200, 409])('pass a link the server answers with its file, or why not (%i), on to it', async (status) => {
    const bypass = shareLinkBypass(TARGET, async () => ({ status }));

    expect(await bypass(PAGE)).toBeUndefined();
  });

  it('give a browser the app\'s page when the server cannot be asked, rather than failing', async () => {
    const bypass = shareLinkBypass(TARGET, async () => {
      throw new TypeError('fetch failed');
    });

    expect(await bypass(PAGE)).toBe('/index.html');
  });

  it('pass what is not a browser\'s navigation on to the server without asking it', async () => {
    let asked = false;
    const bypass = shareLinkBypass(TARGET, async () => {
      asked = true;
      return { status: 404 };
    });

    expect(await bypass({ url: PAGE.url, headers: { accept: '*/*' } })).toBeUndefined();
    expect(asked).toBe(false);
  });
});
