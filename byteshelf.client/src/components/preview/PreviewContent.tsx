import { Button, Icon, getErrorMessage, iconMap } from '../../ui';
import type { DerivedReader } from '../../lib/derived/derivedReader';
import type { Neighbour } from '../../lib/preview/viewerRegistry';
import { usePluginsAwaited } from '../../hooks/usePluginHost';
import type { ShownFile } from '../../hooks/useShownFile';
import { formatBytes } from '../../lib/format';
import type { OpenableFile } from '../../services/fileReading';
import { openFile, opensInTab, saveFiles } from '../fileOpening';
import { PreviewFailure } from './PreviewFailure';
import { PreviewMessage } from './PreviewMessage';
import { PreviewSpinner } from './PreviewSpinner';
import { ViewerChain } from './ViewerChain';

interface PreviewContentProps {
  shown: ShownFile;
  target: OpenableFile;
  /** What plugins made of the file, for its viewers. */
  derived: DerivedReader | null;
  /** The files beside it, which a viewer may read ahead. */
  neighbours: readonly Neighbour[];
}

/**
 * A file in the viewer that takes its type, wherever it is shown: what stands in while its contents are read,
 * a locked one's Unlock, and Download and Open in new tab where no viewer shows it.
 */
export function PreviewContent({ shown: { match, shownBy, contents }, target, derived, neighbours }: PreviewContentProps) {
  const awaitsPlugins = usePluginsAwaited();
  const download = <Button variant="secondary" icon={<Icon icon={iconMap.download} size={16} />} onClick={() => void saveFiles([target])}>Download</Button>;
  // A plugin still loading may show it, or show it better.
  if (awaitsPlugins) return <PreviewSpinner />;

  const openInTab = opensInTab(target.file) && <Button variant="secondary" icon={<Icon icon={iconMap.openInTab} size={16} />} onClick={() => void openFile(target)}>Open in new tab</Button>;
  const noPreview = (message: string) => <PreviewMessage message={message} action={<div className="flex gap-2">{openInTab}{download}</div>} />;
  if (!shownBy || !derived) return noPreview(match?.unavailable ?? 'There is no preview of files of this type.');

  if (contents.status === 'reading') return <PreviewSpinner />;
  if (contents.status === 'waiting') {
    return (
      <PreviewMessage
        message={`The whole file, ${formatBytes(target.file.sizeBytes)}, is read into the browser to show it.`}
        action={<Button onClick={contents.read}>Load</Button>}
      />
    );
  }
  if (contents.status === 'locked') {
    const message = contents.error === null ? 'This file is encrypted.' : getErrorMessage(contents.error, 'Could not unlock the file.');
    return <PreviewMessage message={message} action={<Button onClick={contents.unlock}>Unlock</Button>} />;
  }
  if (contents.status === 'failed') {
    return <PreviewFailure error={contents.error} onTryAgain={contents.retry} />;
  }

  return (
    <ViewerChain
      viewers={shownBy}
      file={target.file}
      content={contents.reader}
      derived={derived}
      neighbours={neighbours}
      failed={<PreviewMessage message="The viewer failed while showing this file." action={download} />}
      none={noPreview(match?.unavailable ?? 'No other viewer shows this file.')}
    />
  );
}
