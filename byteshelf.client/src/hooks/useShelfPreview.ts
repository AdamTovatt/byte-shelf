import type { PagePreview } from '../lib/preview/shownPreview';
import { isNotFound } from '../services/apiClient';
import type { FileReading } from '../services/fileReading';
import type { ShelfFile } from '../services/shelfService';
import { useCloseWhenGone, usePreviewParam } from './usePreviewParam';
import { usePreviewSteps, type PreviewSteps, type ShownFiles } from './usePreviewSteps';
import { useFile } from './useShelfQueries';

export interface ShelfPreview extends PagePreview, Pick<PreviewSteps<ShelfFile>, 'showsInPreview' | 'open'> {}

/** The preview over a shelf's page, of one of the files `shown` there or, alone, of any other live one, read by `reading`. */
export function useShelfPreview(shelf: string, shown: ShownFiles<ShelfFile>, reading: FileReading): ShelfPreview {
  const preview = usePreviewParam();
  const { id, close, wasOpened } = preview;
  const listed = shown.files.find((file) => file.id === id);
  const { data: file, error, isFetching } = useFile(shelf, id, listed);
  const { steps, previous, next, showsInPreview, open } = usePreviewSteps(preview, shown, reading);

  // A file that was gone is asked for again as it is back: gone only once that has been answered.
  const gone = isNotFound(error) && !isFetching;
  useCloseWhenGone(gone, close);

  return {
    isOpen: id !== null && !gone,
    showsInPreview,
    open,
    shown: {
      previewed: file ? { file, reading } : null,
      error,
      steps,
      previous,
      next,
      onClose: close,
      asksPassword: wasOpened,
    },
  };
}
