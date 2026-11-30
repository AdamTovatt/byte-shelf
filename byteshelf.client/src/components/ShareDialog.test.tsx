// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ShareDialog } from './ShareDialog';
import type { ShareLinkOptions } from '../services/linkService';
import type { Entry } from '../services/shelfService';
import { button, dialogTitles, press } from '../test/dom';
import { shelfDirectory, shelfFile } from '../test/shelfFiles';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('the share dialog', () => {
  let root: Root;
  let shared: ReturnType<typeof vi.fn<(options: ShareLinkOptions) => void>>;
  let closed: ReturnType<typeof vi.fn<() => void>>;

  async function show(entry: Entry): Promise<void> {
    await act(async () => root.render(<ShareDialog entry={entry} onClose={closed} onShare={shared} />));
  }

  function choose(label: string): void {
    const radio = Array.from(document.querySelectorAll<HTMLLabelElement>('label')).find((each) => each.textContent?.startsWith(label))?.querySelector('input');
    if (!radio) throw new Error(`No choice "${label}".`);
    act(() => radio.click());
  }

  beforeEach(() => {
    shared = vi.fn<(options: ShareLinkOptions) => void>();
    closed = vi.fn<() => void>();
    root = createRoot(document.body.appendChild(document.createElement('div')));
  });

  afterEach(() => {
    act(() => root.unmount());
    document.body.innerHTML = '';
  });

  it('is titled by what it shares', async () => {
    await show({ kind: 'file', value: shelfFile('report.pdf') });

    expect(dialogTitles()).toEqual(['Share report.pdf']);
  });

  it('makes a file a page that works for a day unless told otherwise', async () => {
    await show({ kind: 'file', value: shelfFile('report.pdf') });

    await press('Copy link');

    expect(shared).toHaveBeenCalledWith({ opens: 'page', expiresInMinutes: 24 * 60 });
    expect(closed).toHaveBeenCalled();
  });

  it('makes a file the file itself, for as long as is chosen', async () => {
    await show({ kind: 'file', value: shelfFile('report.pdf') });

    choose('Just the file');
    await press('7 days');
    await press('Copy link');

    expect(shared).toHaveBeenCalledWith({ opens: 'file', expiresInMinutes: 7 * 24 * 60 });
  });

  it('asks a folder only how long its link works, which opens as a page', async () => {
    await show({ kind: 'directory', value: shelfDirectory('/holiday'), sizeBytes: 0, fileCount: 0, encryptedFileCount: 0 });

    await press('1 hour');
    await press('Copy link');

    expect(document.body.textContent).not.toContain('Opens as');
    expect(shared).toHaveBeenCalledWith({ opens: 'page', expiresInMinutes: 60 });
  });

  it('makes nothing when cancelled', async () => {
    await show({ kind: 'file', value: shelfFile('report.pdf') });

    await act(async () => button('Cancel')?.click());

    expect(shared).not.toHaveBeenCalled();
    expect(closed).toHaveBeenCalled();
  });
});
