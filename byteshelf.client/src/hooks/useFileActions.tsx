import { useCallback } from 'react';
import { PluginDialog } from '../components/PluginDialog';
import { useShowDialog } from '../contexts/DialogHost';
import { shelfDocuments } from '../lib/plugins/documentsSource';
import { fileActionsFor, type OfferedAction } from '../lib/plugins/offeredActions';
import type { ClosableReader } from '../lib/content/contentReader';
import { openableReader } from '../lib/content/openableReader';
import { isAbortError } from '../lib/abort';
import { runOrToast } from '../lib/utils';
import type { DrawDialog } from '../lib/drawDialog';
import type { OpenableFile } from '../services/fileReading';
import type { ShelfFile } from '../services/shelfService';
import { useClosedWhenGone } from './useClosedWhenGone';
import { usePluginHost } from './usePluginHost';

/** The plugins' file actions on one shelf. */
export interface FileActions {
  /** Those a file has. */
  actionsFor: (file: ShelfFile) => OfferedAction[];
  run: (offered: OfferedAction, target: OpenableFile<ShelfFile>) => Promise<void>;
}

/** The plugins' actions for the live files of a shelf. */
export function useFileActions(shelf: string): FileActions {
  const { plugins } = usePluginHost();
  const show = useShowDialog();

  // Closed with the page, also while an action is still at it.
  const readingRef = useClosedWhenGone<ClosableReader>();

  const run = useCallback(async ({ pluginId, action }: OfferedAction, target: OpenableFile<ShelfFile>): Promise<void> => {
    const content = openableReader(target);
    readingRef.current.open.add(content);
    const closing: Promise<void>[] = [];

    function showDialog(draw: DrawDialog): void {
      closing.push(show((close) => (
        <PluginDialog pluginId={pluginId} documents={shelfDocuments(shelf)} title={action.label} draw={draw} close={close} />
      )).closed);
    }

    await runOrToast(async () => {
      try {
        await action.run({ shelf, file: target.file, content, showDialog });
      } catch (caught) {
        // Given up by the person, such as at the password prompt: they know.
        if (!isAbortError(caught)) throw caught;
      }
    }, `${action.label} failed`);

    // One may show another before it closes.
    for (let closed = closing.shift(); closed; closed = closing.shift()) await closed;
    readingRef.current.open.delete(content);
    content.close();
  }, [shelf, show, readingRef]);

  return { actionsFor: (file) => fileActionsFor(plugins, file), run };
}
