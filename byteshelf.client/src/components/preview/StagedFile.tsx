import { getErrorMessage } from '../../ui';
import type { ViewerStage } from '../../hooks/useViewerStage';
import type { ViewedFile } from '../../services/shelfService';
import { PreviewContent } from './PreviewContent';
import { PreviewMessage } from './PreviewMessage';
import { PreviewSpinner } from './PreviewSpinner';

/** The file of `stage` in its viewer; while its record loads, a spinner, or why it could not be loaded (`error`). */
export function StagedFile<F extends ViewedFile>({ stage: { shown, derived, neighbours }, error }: { stage: ViewerStage<F>; error: Error | null }) {
  if (shown.target) return <PreviewContent shown={shown} target={shown.target} derived={derived} neighbours={neighbours} />;
  return error ? <PreviewMessage message={getErrorMessage(error, 'Could not load the file.')} /> : <PreviewSpinner />;
}
