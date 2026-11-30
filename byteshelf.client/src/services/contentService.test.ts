// @vitest-environment happy-dom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { installFakeWebLocks } from '../test/fakeWebLocks';
import { inAnHour, stubServer } from '../test/fakeServer';
import { saveTokens } from './authService';
import { shelfFile } from '../test/shelfFiles';
import { deletedContent, liveContent, sharedContent } from './contentService';

describe('a shelf\'s contents', () => {
  beforeEach(() => {
    localStorage.clear();
    installFakeWebLocks();
    saveTokens({ token: 't', expiresAt: inAnHour(), refreshToken: 'r' });
  });

  afterEach(() => vi.unstubAllGlobals());

  it.each([[5, 5], [5, 2]])('from %i up to %i are none, and not asked for', async (start, end) => {
    const sent = stubServer(async () => new Response('abcdef'));

    expect((await liveContent('docs').readRange('f', start, end)).size).toBe(0);
    expect(sent).toEqual([]);
  });

  it('are not read from an answer that carries none', async () => {
    stubServer(async () => new Response(null));

    await expect(liveContent('docs').open('f', new AbortController().signal)).rejects.toThrow('The server sent no contents.');
  });

  it.each([
    ['live', liveContent('docs')],
    ['deleted', deletedContent('docs', 'del', null)],
  ])('%s, and what plugins made of them, have an address only while the session goes on', async (_, source) => {
    stubServer(async () => new Response(null, { status: 401 }));
    expect(await source.navigationUrl('f', false)).toContain('id=f');
    expect(await source.derived('f', 'preview').navigationUrl('1')).toContain('kind=preview&v=1');

    localStorage.clear();
    await expect(source.navigationUrl('f', false)).rejects.toThrow('The session has ended.');
    await expect(source.derived('f', 'preview').navigationUrl('1')).rejects.toThrow('The session has ended.');
  });
});

describe('what a share link reaches', () => {
  beforeEach(() => {
    localStorage.clear();
    installFakeWebLocks();
    // Whoever is signed in here, the link is read as anyone who holds it.
    saveTokens({ token: 't', expiresAt: inAnHour(), refreshToken: 'r' });
  });

  afterEach(() => vi.unstubAllGlobals());

  it('is read through the link alone, with no token', async () => {
    const sent = stubServer(async () => new Response('abc', { headers: { ETag: '"e"' } }));
    const source = sharedContent('Code12345678');

    await source.read('f');
    await source.readRange('f', 0, 2);
    await source.derived('f', 'thumbnail').version(new AbortController().signal);

    expect(sent).toEqual([
      'GET /api/shares/Code12345678/content?id=f',
      'GET /api/shares/Code12345678/content?id=f',
      'HEAD /api/shares/Code12345678/derived?id=f&kind=thumbnail',
    ]);
  });

  it('is opened as a stream through the link, with no token', async () => {
    const sent = stubServer(async () => new Response('abc'));

    const stream = await sharedContent('Code12345678').open('f', new AbortController().signal);

    expect(await new Response(stream).text()).toBe('abc');
    expect(sent).toEqual(['GET /api/shares/Code12345678/content?id=f']);
  });

  it('has none past its end, as the server answers a range of an empty file', async () => {
    stubServer(async () => new Response(null, { status: 416 }));

    expect((await sharedContent('Code12345678').readRange('f', 0, 2)).size).toBe(0);
  });

  it('has an address with no session at all', async () => {
    localStorage.clear();
    const source = sharedContent('Code12345678');

    expect(await source.navigationUrl('f', true)).toBe('/api/shares/Code12345678/content?id=f&download=true');
    expect(await source.derived('f', 'preview').navigationUrl('1')).toBe('/api/shares/Code12345678/derived?id=f&kind=preview&v=1');
  });

  it('holds no encrypted file, so names no folder that opens one', async () => {
    expect(await sharedContent('Code12345678').encryptedFolderOf(shelfFile('a.txt'))).toBeNull();
  });
});
