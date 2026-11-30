import { useEffect, useMemo } from 'react';
import { Button, Icon, iconMap } from '../../ui';
// Straight from its module: the ui index is what plugins are promised, and the share page's theme is not theirs.
import { DarkTheme } from '../../ui/components/ui/DarkTheme';
import { useDerivedReaders } from '../../hooks/useDerivedReaders';
import { formatBytes } from '../../lib/format';
import { useViewerPreviewHost } from '../../lib/preview/viewerPreview';
import type { ContentSource } from '../../services/contentService';
import { sharedReadable, type Share, type SharedFile } from '../../services/shareService';
import { saveFiles } from '../fileOpening';
import { FloatingBars } from '../preview/FloatingBars';
import { useShownFile } from '../../hooks/useShownFile';
import { PreviewContent } from '../preview/PreviewContent';
import { ShareExpiry, ShareTopBar } from './ShareChrome';

interface SharedFileViewProps {
  share: Share;
  file: SharedFile;
  /** The link's files (`sharedContent`). */
  source: ContentSource;
}

/**
 * A file link's page: the file's name and size with Download, the file in the viewer the app's preview shows
 * it in, its controls in the bar at the bottom, and when the link stops working.
 */
export function SharedFileView({ share, file, source }: SharedFileViewProps) {
  const previewed = useMemo(() => sharedReadable(file, source), [file, source]);
  const shown = useShownFile(previewed, false);
  const [derived] = useDerivedReaders([shown.shownBy ? { file: previewed.file, source } : null]);
  const host = useViewerPreviewHost();
  const { offer } = host;
  const { target } = shown;

  // The page is the viewer's preview: the keys pressed on it are the viewer's, as a player's space.
  useEffect(() => {
    document.addEventListener('keydown', offer);
    return () => document.removeEventListener('keydown', offer);
  }, [offer]);

  return (
    <div className="flex h-dvh flex-col bg-canvas text-fg">
      <ShareTopBar
        title={file.name}
        subtitle={`${formatBytes(file.sizeBytes)} · shared with you from ByteShelf`}
        action={<Button variant="main" icon={<Icon icon={iconMap.download} size={16} />} onClick={() => void saveFiles([target])}>Download</Button>}
      />
      {/* On black, as the app's preview shows a file, and drawn in the dark theme so that it reads there. */}
      <DarkTheme className="flex min-h-0 flex-1 flex-col bg-black text-fg">
        <FloatingBars host={host} steps={null}>
          <PreviewContent shown={shown} target={target} derived={derived} neighbours={[]} />
        </FloatingBars>
      </DarkTheme>
      <ShareExpiry expiresAt={share.expiresAt} />
    </div>
  );
}
