import { useCallback, useEffect, useMemo, useRef } from 'react';
import { openFile } from '../components/fileOpening';
import { neighboursOf, type Steps } from '../lib/preview/neighbours';
import { runOrToast } from '../lib/utils';
import { openable, type FileReading, type ReadableFile } from '../services/fileReading';
import type { ViewedFile } from '../services/shelfService';
import { usePluginsSettled } from './usePluginHost';
import type { PreviewParam } from './usePreviewParam';
import { useViewers } from './useViewers';

/** The files a page shows, which its preview goes through. */
export interface ShownFiles<F extends ViewedFile> {
  files: F[];
  /** Given while more follow, as a search's next page: fetches them. */
  fetchMore?: () => Promise<FetchedFiles<F>>;
}

/** All the files shown once more were fetched, and whether more still follow. */
export interface FetchedFiles<F extends ViewedFile> {
  files: F[];
  more: boolean;
}

/** How a page's preview goes through the files it shows, and how a file shown there opens. */
export interface PreviewSteps<F extends ViewedFile> {
  /** The previewed file's place among the shown files a viewer takes; null when it is not one of them. */
  steps: Steps | null;
  previous: ReadableFile<F> | null;
  next: ReadableFile<F> | null;
  /** Whether a file opens in the preview: a viewer shows it in this browser, or one of a plugin still loading may. */
  showsInPreview: (file: F) => boolean;
  /** Opens a file in the preview, or in a new tab when it does not open there. */
  open: (file: F) => void;
}

/**
 * The steps of the preview `preview` through the files `shown`, all read by `reading`: only those a viewer
 * takes, as a file no viewer takes opens in a new tab instead.
 */
export function usePreviewSteps<F extends ViewedFile>(preview: PreviewParam, shown: ShownFiles<F>, reading: FileReading): PreviewSteps<F> {
  const { id, open, moveTo } = preview;
  const viewers = useViewers();
  const pluginsSettled = usePluginsSettled();
  const takes = useCallback((each: F) => viewers.viewerFor(each) !== null, [viewers]);
  const previewable = useMemo(() => shown.files.filter(takes), [shown.files, takes]);

  const current = useRef(id);
  useEffect(() => {
    current.current = id;
  }, [id]);

  /** Moves on to the next file a viewer takes, fetching more until there is one, or no more follow. */
  function moveFurther(fetchMore: () => Promise<FetchedFiles<F>>): Promise<void> {
    return runOrToast(async () => {
      let fetched: FetchedFiles<F>;
      do {
        fetched = await fetchMore();
        // Moved on or closed meanwhile, the answer is no longer wanted.
        if (current.current !== id) return;
        const next = neighboursOf(fetched.files.filter(takes), id!)?.next;
        if (next) return moveTo(next.id);
      } while (fetched.more);
    }, 'Could not fetch more files');
  }

  const { fetchMore } = shown;
  const among = id === null ? null : neighboursOf(previewable, id);
  const steps: Steps | null = among && {
    position: among.position,
    count: among.count,
    more: fetchMore !== undefined,
    toPrevious: among.previous && (() => moveTo(among.previous!.id)),
    toNext: among.next ? () => moveTo(among.next!.id) : fetchMore ? () => void moveFurther(fetchMore) : null,
  };

  function showsInPreview(file: F): boolean {
    return Boolean(viewers.viewerFor(file)?.viewers.length) || !pluginsSettled;
  }

  return {
    steps,
    previous: among?.previous ? { file: among.previous, reading } : null,
    next: among?.next ? { file: among.next, reading } : null,
    showsInPreview,
    open: (opened) => {
      if (showsInPreview(opened)) open(opened.id);
      else void openFile(openable({ file: opened, reading }));
    },
  };
}
