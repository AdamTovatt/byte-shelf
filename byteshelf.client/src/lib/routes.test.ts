import { describe, expect, it } from 'vitest';
import { ROUTES, afterSignIn } from './routes';

describe('where signing in goes', () => {
  it('goes back to the page of this app that sent the browser there', () => {
    expect(afterSignIn({ returnTo: '/connect?request=req-1' })).toBe('/connect?request=req-1');
  });

  it.each([
    ['no state', null],
    ['state without a page', {}],
    ['another site', { returnTo: 'https://evil.example/' }],
    ['another site without a scheme', { returnTo: '//evil.example/' }],
    ['not a path', { returnTo: 42 }],
  ])('goes home for %s', (_, state) => {
    expect(afterSignIn(state)).toBe(ROUTES.HOME);
  });
});
