// @vitest-environment happy-dom
import { act, type ReactElement } from 'react';
import toast from 'react-hot-toast';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { RunningPlugin } from '../lib/plugins/pluginHost';
import type { ReactionCount } from '../lib/reactions';
import type { ShelfFile } from '../services/shelfService';
import { labelled } from '../test/dom';
import { json, stubServer } from '../test/fakeServer';
import { shelfDirectory, shelfFile } from '../test/shelfFiles';
import { renderShelfPage, row, signIn } from '../test/shelfPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const plugins = vi.hoisted(() => ({ state: { plugins: [] as RunningPlugin[], failures: new Map<string, string>() } }));

vi.mock('../hooks/usePluginHost', () => ({
  usePluginHost: () => plugins.state,
  usePluginsSettled: () => true,
  usePluginsAwaited: () => false,
}));

/** A change a PUT of reactions asked for. */
interface Asked {
  paths: string[];
  reaction: string;
  given: boolean;
}

describe('reactions on the shelf page', () => {
  let leave: () => void;
  let container: HTMLDivElement;
  let sent: string[];
  let files: ShelfFile[];
  let asked: Asked[];
  let refused: boolean;

  beforeEach(async () => {
    signIn();
    files = [shelfFile('a.txt', { reactions: [{ reaction: 'love', count: 2, mine: false }, { reaction: 'done', count: 1, mine: true }] }), shelfFile('b.txt')];
    asked = [];
    refused = false;
    sent = stubServer(async (request) => {
      const url = new URL(request.url);
      if (url.pathname === '/api/shelves/docs/files/reactions' && request.method === 'PUT') {
        const change = await request.json() as Asked;
        asked.push(change);
        if (refused) return json([{ path: change.paths[0], error: { message: 'The shelf is read-only here.', code: 'read_only' } }]);
        return json([{ path: change.paths[0], file: react(change) }]);
      }
      if (url.pathname === '/api/shelves/docs/search') return json({ files: [], nextCursor: null });
      if (url.pathname === '/api/shelves/docs/directories/encryption') return json({ encryptedBy: null });
      if (url.pathname === '/api/shelves/docs/entries') return json({ directory: shelfDirectory('/'), directories: [], files });
      return json({ message: 'Not here.' }, 404);
    });
    ({ container, leave } = await renderShelfPage('/shelves/docs'));
    await vi.waitFor(() => expect(row('b.txt')).not.toBeNull());
  });

  afterEach(() => {
    leave();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  /** Applies `change` to the file it names, as the server does, and answers the file. */
  function react({ paths: [path], reaction, given }: Asked): ShelfFile {
    const index = files.findIndex((file) => file.path === path);
    const counts = (files[index].reactions ?? []).filter((count) => count.reaction !== reaction);
    const was = files[index].reactions?.find((count) => count.reaction === reaction);
    const others = (was?.count ?? 0) - (was?.mine ? 1 : 0);
    const count = others + (given ? 1 : 0);
    const changed: ReactionCount[] = count === 0 ? counts : [...counts, { reaction: reaction as ReactionCount['reaction'], count, mine: given }];
    files[index] = { ...files[index], reactions: changed.length === 0 ? null : changed };
    return files[index];
  }

  function click(target: Element): void {
    act(() => {
      target.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }));
    });
  }

  /** The chip labelled `label` in the row of `name`. */
  function chip(name: string, label: string): HTMLButtonElement | null {
    return row(name)!.closest('[data-selectable-row]')!.querySelector(`[role="group"][aria-label="Reactions"] button[aria-label="${label}"]`);
  }

  async function openMenu(name: string): Promise<void> {
    click(labelled(`Actions for ${name}`)!);
    await vi.waitFor(() => expect(document.querySelector('[role="group"][aria-label="React"]')).not.toBeNull());
  }

  function picked(label: string): HTMLButtonElement {
    return document.querySelector(`[role="group"][aria-label="React"] button[aria-label="${label}"]`)!;
  }

  it('shows each kind given as a chip with its count, pressed where the reader gave it', () => {
    expect(chip('a.txt', 'Love: 2')!.getAttribute('aria-pressed')).toBe('false');
    expect(chip('a.txt', 'Done: 1')!.getAttribute('aria-pressed')).toBe('true');
    expect(chip('a.txt', 'Love: 2')!.textContent).toBe('❤️2');
    expect(row('b.txt')!.closest('[data-selectable-row]')!.querySelector('[aria-label="Reactions"]')).toBeNull();
  });

  it('gives the reader\'s own with a click on a chip they did not give, and the row shows it', async () => {
    click(chip('a.txt', 'Love: 2')!);

    await vi.waitFor(() => expect(chip('a.txt', 'Love: 3')?.getAttribute('aria-pressed')).toBe('true'));
    expect(asked).toEqual([{ paths: ['/a.txt'], reaction: 'love', given: true }]);
  });

  it('takes the reader\'s own back with a click on a chip they gave, and the chip goes with the last', async () => {
    click(chip('a.txt', 'Done: 1')!);

    await vi.waitFor(() => expect(chip('a.txt', 'Done: 1')).toBeNull());
    expect(asked).toEqual([{ paths: ['/a.txt'], reaction: 'done', given: false }]);
    expect(chip('a.txt', 'Love: 2')).not.toBeNull();
  });

  it('gives a kind not given yet from the picker in the file\'s menu, which closes', async () => {
    await openMenu('b.txt');
    expect(picked('Love').getAttribute('aria-pressed')).toBe('false');

    click(picked('To look at'));

    await vi.waitFor(() => expect(chip('b.txt', 'To look at: 1')).not.toBeNull());
    expect(asked).toEqual([{ paths: ['/b.txt'], reaction: 'toLookAt', given: true }]);
    expect(document.querySelector('[role="group"][aria-label="React"]')).toBeNull();
  });

  it('takes back from the picker a kind the reader gave', async () => {
    await openMenu('a.txt');
    expect(picked('Done').getAttribute('aria-pressed')).toBe('true');

    click(picked('Done'));

    await vi.waitFor(() => expect(asked).toEqual([{ paths: ['/a.txt'], reaction: 'done', given: false }]));
    await vi.waitFor(() => expect(chip('a.txt', 'Done: 1')).toBeNull());
  });

  it('says in a toast naming the file when a reaction is refused', async () => {
    const said = vi.spyOn(toast, 'error').mockReturnValue('');
    refused = true;

    click(chip('a.txt', 'Love: 2')!);

    await vi.waitFor(() => expect(said).toHaveBeenCalledTimes(1));
    expect((said.mock.calls[0][0] as ReactElement).props).toEqual({ before: 'Could not react to', name: 'a.txt', reason: 'The shelf is read-only here.' });
    expect(chip('a.txt', 'Love: 2')!.getAttribute('aria-pressed')).toBe('false');
  });

  it('searches by a reaction anyone gave, then by only the reader\'s, and says what it looked for', async () => {
    click(container.querySelector('button[aria-label="Search options"]')!);
    const love = await vi.waitFor(() => {
      const found = document.querySelector<HTMLButtonElement>('[role="group"][aria-label="Reaction"] button[aria-label="Reaction Love"]');
      expect(found).not.toBeNull();
      return found!;
    });

    click(love);
    await vi.waitFor(() => expect(sent).toContain('GET /api/shelves/docs/search?under=%2F&reaction=love Bearer t'));
    await vi.waitFor(() => expect(container.textContent).toContain('No file here or below marked ❤️ Love.'));

    const mine = Array.from(document.querySelectorAll<HTMLButtonElement>('[aria-label="Search options"] button')).find((button) => button.textContent === 'Only mine')!;
    click(mine);
    await vi.waitFor(() => expect(sent).toContain('GET /api/shelves/docs/search?under=%2F&myReaction=love Bearer t'));
    await vi.waitFor(() => expect(container.textContent).toContain('No file here or below you marked ❤️ Love.'));
  });

  it('lets go of the reaction picked again, and of Only mine with it', async () => {
    click(container.querySelector('button[aria-label="Search options"]')!);
    const love = () => document.querySelector<HTMLButtonElement>('[role="group"][aria-label="Reaction"] button[aria-label="Reaction Love"]');
    const onlyMine = () => Array.from(document.querySelectorAll<HTMLButtonElement>('[aria-label="Search options"] button')).find((button) => button.textContent === 'Only mine');
    click(await vi.waitFor(() => {
      expect(love()).not.toBeNull();
      return love()!;
    }));
    click(await vi.waitFor(() => {
      expect(onlyMine()).toBeDefined();
      return onlyMine()!;
    }));
    await vi.waitFor(() => expect(sent).toContain('GET /api/shelves/docs/search?under=%2F&myReaction=love Bearer t'));

    click(love()!);

    await vi.waitFor(() => expect(love()!.getAttribute('aria-pressed')).toBe('false'));
    expect(onlyMine()).toBeUndefined();
    click(love()!);
    await vi.waitFor(() => expect(onlyMine()?.getAttribute('aria-pressed')).toBe('false'));
  });
});
