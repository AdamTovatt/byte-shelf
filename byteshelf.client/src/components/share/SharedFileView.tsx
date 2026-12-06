import { useEffect, useMemo } from 'react';
import { Button, Icon, iconMap } from '../../ui';
// Straight from its module: the ui index is what plugins are promised, and the share page's theme is not theirs.
import { DarkTheme } from '../../ui/components/ui/DarkTheme';
import { formatBytes } from '../../lib/format';
import type { ContentSource } from '../../services/contentService';
import { asViewedFile, sharedReading, type Share, type SharedFile } from '../../services/shareService';
import { saveFiles } from '../fileOpening';
import { FloatingBars } from '../preview/FloatingBars';
import { useViewerStage } from '../../hooks/useViewerStage';
import { StagedFile } from '../preview/StagedFile';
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
  const previewed = useMemo(() => ({ file: asViewedFile(file), reading: sharedReading(source) }), [file, source]);
  const stage = useViewerStage(previewed, false);
  const { host, shown: { target } } = stage;
  const { offer } = host;

  // The page is the viewer's preview: every key pressed on it is offered to the viewer, as a player's space.
  useEffect(() => {
    document.addEventListener('keydown', offer);
    return () => document.removeEventListener('keydown', offer);
  }, [offer]);

  return (
    <div className="flex h-dvh flex-col bg-canvas text-fg">
      <ShareTopBar
        title={file.name}
        subtitle={`${formatBytes(file.sizeBytes)} · shared with you from ByteShelf`}
        action={<Button variant="main" icon={<Icon icon={iconMap.download} size={16} />} onClick={() => { if (target) void saveFiles([target]); }}>Download</Button>}
      />
      {/* On black, as the app's preview shows a file, and drawn in the dark theme so that it reads there. */}
      <DarkTheme className="flex min-h-0 flex-1 flex-col bg-black text-fg">
        <FloatingBars host={host} steps={null}>
          <StagedFile stage={stage} error={null} />
        </FloatingBars>
      </DarkTheme>
      <ShareExpiry expiresAt={share.expiresAt} />
    </div>
  );
}
