import { Suspense } from 'react';
import { Spinner } from '../ui';
import { PluginIdentity } from '../contexts/PluginIdentity';
import { DocumentsOf } from '../hooks/usePluginDocuments';
import type { DocumentsSource } from '../lib/plugins/documentsSource';
import { ErrorBoundary } from './ErrorBoundary';
import { FormDialog } from './FormDialog';
import type { DrawDialog } from '../lib/drawDialog';

interface PluginDialogProps {
  pluginId: string;
  /** Where what plugins keep about the files is read: drawn over the app, the dialog is in no page that says. */
  documents: DocumentsSource;
  /** What it is of, which it is called while it loads and when it fails. */
  title: string;
  draw: DrawDialog;
  close: () => void;
}

/** A dialog a plugin draws; one that still loads, or that fails, says so instead. */
export function PluginDialog({ pluginId, documents, title, draw, close }: PluginDialogProps) {
  return (
    <ErrorBoundary fallback={<FormDialog open title={title} onClose={close} error="The dialog failed." />}>
      <Suspense fallback={<FormDialog open title={title} onClose={close}><Spinner /></FormDialog>}>
        <PluginIdentity id={pluginId}>
          <DocumentsOf.Provider value={documents}>
            <Drawn draw={draw} close={close} />
          </DocumentsOf.Provider>
        </PluginIdentity>
      </Suspense>
    </ErrorBoundary>
  );
}

/** Calls `draw` as it is drawn itself, so what that throws is caught around it. */
function Drawn({ draw, close }: Pick<PluginDialogProps, 'draw' | 'close'>) {
  return draw(close);
}
