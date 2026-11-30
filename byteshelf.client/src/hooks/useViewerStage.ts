import { useMemo } from 'react';
import type { DerivedReader } from '../lib/derived/derivedReader';
import { useViewerPreviewHost, type ViewerPreviewHost } from '../lib/preview/viewerPreview';
import type { Neighbour } from '../lib/preview/viewerRegistry';
import type { ReadableFile } from '../services/fileReading';
import type { ViewedFile } from '../services/shelfService';
import { useDerivedReaders, type DerivedOf } from './useDerivedReaders';
import { useShownFile, type ShownFile } from './useShownFile';

/** What a file shown in its viewer needs, wherever it is shown: over a page, or as a share link's page. */
export interface ViewerStage<F extends ViewedFile> {
  shown: ShownFile<F>;
  /** What plugins made from it; null while no viewer shows it. */
  derived: DerivedReader | null;
  /** The files beside it, with what plugins made from them, for its viewer to have ready. */
  neighbours: Neighbour[];
  /**
   * What its viewer is given of the page around it. The keys pressed are offered to it (`offer`) by what
   * shows it, which alone knows when they are its own: an overlay hears them while it is on top, a page always.
   */
  host: ViewerPreviewHost;
}

/** `previewed` in the viewer that takes it, with `previous` and `next` beside it; as `useShownFile` for `asksPassword`. */
export function useViewerStage<F extends ViewedFile>(
  previewed: ReadableFile<F> | null,
  asksPassword: boolean,
  previous: ReadableFile | null = null,
  next: ReadableFile | null = null,
): ViewerStage<F> {
  const shown = useShownFile(previewed, asksPassword);
  const [derived, previousDerived, nextDerived] = useDerivedReaders([shown.shownBy ? derivedOf(previewed) : null, derivedOf(previous), derivedOf(next)]);
  const neighbours = useMemo(
    () => [...neighbour(previous?.file, previousDerived), ...neighbour(next?.file, nextDerived)],
    [previous?.file, previousDerived, next?.file, nextDerived],
  );
  const host = useViewerPreviewHost();
  return { shown, derived, neighbours, host };
}

function derivedOf(readable: ReadableFile | null): DerivedOf | null {
  return readable && { file: readable.file, source: readable.reading.source };
}

function neighbour(file: ViewedFile | undefined, derived: DerivedReader | null): Neighbour[] {
  return file && derived ? [{ file, derived }] : [];
}
