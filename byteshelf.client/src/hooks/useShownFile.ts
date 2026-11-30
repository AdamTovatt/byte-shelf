import type { ShownBy, ViewerMatch } from '../lib/preview/viewerRegistry';
import { openable, type OpenableFile, type ReadableFile } from '../services/fileReading';
import type { ViewedFile } from '../services/shelfService';
import { usePreviewContents, type PreviewContents } from './usePreviewContents';
import { useViewers } from './useViewers';

/** A file as a preview shows it: the viewers that take it, its contents as they are read for them, and it to open and save. */
export interface ShownFile<F extends ViewedFile = ViewedFile> {
  match: ViewerMatch | null;
  /** The viewers that show it, in order; null when none in this browser does. */
  shownBy: readonly ShownBy[] | null;
  contents: PreviewContents;
  /** It, opened and saved with the contents read for the viewers; null while its record loads. */
  target: OpenableFile<F> | null;
}

/** `previewed` as a preview shows it, a locked one's password asked for as it shows when `asksPassword`. */
export function useShownFile<F extends ViewedFile>(previewed: ReadableFile<F>, asksPassword: boolean): ShownFile<F> & { target: OpenableFile<F> };
export function useShownFile<F extends ViewedFile>(previewed: ReadableFile<F> | null, asksPassword: boolean): ShownFile<F>;
export function useShownFile<F extends ViewedFile>(previewed: ReadableFile<F> | null, asksPassword: boolean): ShownFile<F> {
  const viewers = useViewers();
  const match = previewed ? viewers.viewerFor(previewed.file) : null;
  const shownBy = match?.viewers.length ? match.viewers : null;
  const { contents, readWhole } = usePreviewContents(shownBy ? previewed : null, asksPassword);
  return { match, shownBy, contents, target: previewed && openable(previewed, readWhole ?? undefined) };
}
