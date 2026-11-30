import { useMemo, useState, type ReactNode } from 'react';
import { Modal, getErrorMessage, iconMap } from '../../ui';
import type { DerivedReader } from '../../lib/derived/derivedReader';
import { BackdropClick } from '../../lib/preview/backdropClick';
import type { Steps } from '../../lib/preview/neighbours';
import type { ShownPreview } from '../../lib/preview/shownPreview';
import { ZoomedSwipe, type Swipes } from '../../lib/preview/swipe';
import { useViewerPreviewHost } from '../../lib/preview/viewerPreview';
import type { Neighbour } from '../../lib/preview/viewerRegistry';
import type { FileActions } from '../../hooks/useFileActions';
import { useDerivedReaders, type DerivedOf } from '../../hooks/useDerivedReaders';
import { useNoPullToRefresh } from '../../hooks/useNoPullToRefresh';
import { useSwipe } from '../../hooks/useSwipe';
import { isPlainKey, isTypingTarget } from '../../lib/keys';
import type { OpenableFile, ReadableFile } from '../../services/fileReading';
import type { ShelfFile, ViewedFile } from '../../services/shelfService';
import { FileDetailsDialog } from '../FileDetailsDialog';
import { openFile, opensInTab, saveFiles } from '../fileOpening';
import { FileActionsMenu } from './FileActionsMenu';
import { BarButton, FloatingBars } from './FloatingBars';
import { useShownFile } from '../../hooks/useShownFile';
import { PreviewContent } from './PreviewContent';
import { PreviewMessage } from './PreviewMessage';
import { PreviewSpinner } from './PreviewSpinner';

interface FilePreviewProps<F extends ViewedFile> extends ShownPreview<F> {
  /** For a live file: what is done with it on its shelf (`LiveFilePreview`). */
  live?: LiveParts<F>;
}

/** What a preview of a live file has besides: its Details, over the preview until `close`, and a menu of the plugins' actions. */
interface LiveParts<F extends ViewedFile> {
  details: (file: F, close: () => void) => ReactNode;
  menu: (target: OpenableFile<F>) => ReactNode;
}

/** A live file of `shelf` in the preview, with its Details and the plugins' `actions`. */
export function LiveFilePreview({ shelf, actions, ...shown }: ShownPreview<ShelfFile> & { shelf: string; actions: FileActions }) {
  const live: LiveParts<ShelfFile> = {
    details: (file, close) => <FileDetailsDialog shelf={shelf} file={file} onClose={close} />,
    menu: (target) => <FileActionsMenu actions={actions} target={target} />,
  };
  return <FilePreview {...shown} live={live} />;
}

/**
 * A file over its page, in the viewer that takes its type: its name, where it stands among the files
 * beside it (the arrow keys and a swipe across move between them, and a swipe down closes it), and saving
 * it and opening it in a tab.
 */
export function FilePreview<F extends ViewedFile>({ previewed, error, steps, previous, next, onClose, live, asksPassword }: FilePreviewProps<F>) {
  const [detailing, setDetailing] = useState(false);
  const file = previewed?.file;
  const shownFile = useShownFile(previewed, asksPassword);
  const [derived, previousDerived, nextDerived] = useDerivedReaders([shownFile.shownBy ? derivedOf(previewed) : null, derivedOf(previous), derivedOf(next)]);
  const neighbours = useMemo(() => [...neighbour(previous?.file, previousDerived), ...neighbour(next?.file, nextDerived)], [previous?.file, previousDerived, next?.file, nextDerived]);
  const { target } = shownFile;
  const swipes: Swipes = { onLeft: steps?.toNext, onRight: steps?.toPrevious, onDown: onClose };
  const swipe = useSwipe(swipes);
  const host = useViewerPreviewHost();
  useNoPullToRefresh();

  /** A key it hears as the overlay on top: the viewer's first, then a step to the file beside it. */
  function onKeyDown(event: KeyboardEvent): void {
    host.offer(event);
    if (!isPlainKey(event) || event.defaultPrevented || ownsArrowKeys(event.target)) return;
    const step = event.key === 'ArrowLeft' ? steps?.toPrevious : event.key === 'ArrowRight' ? steps?.toNext : null;
    if (!step) return;
    event.preventDefault();
    step();
  }

  const title = file?.name ?? 'Preview';

  return (
    <Modal isOpen variant="fullscreen" title={title} onClose={onClose} onKeyDown={onKeyDown}>
      <FloatingBars
        title={title}
        host={host}
        steps={steps && <StepButtons steps={steps} />}
        actions={(
          <>
            {target && (
              <>
                <BarButton icon={iconMap.download} aria-label="Download" title="Download" onClick={() => void saveFiles([target])} />
                {opensInTab(target.file) && <BarButton icon={iconMap.openInTab} aria-label="Open in new tab" title="Open in new tab" onClick={() => void openFile(target)} />}
                {live && <BarButton icon={iconMap.info} aria-label="Details" title="Details" onClick={() => setDetailing(true)} />}
                {live?.menu(target)}
              </>
            )}
            <BarButton icon={iconMap.close} aria-label="Close" title="Close" onClick={onClose} />
          </>
        )}
      >
        <div className="flex min-h-0 flex-1 flex-col" {...swipe}>
          <BackdropClick.Provider value={onClose}>
            <ZoomedSwipe.Provider value={swipes}>
              {target ? <PreviewContent shown={shownFile} target={target} derived={derived} neighbours={neighbours} /> : error ? <PreviewMessage message={getErrorMessage(error, 'Could not load the file.')} /> : <PreviewSpinner />}
            </ZoomedSwipe.Provider>
          </BackdropClick.Provider>
        </div>
      </FloatingBars>
      {/* Beside the bars, not in what they float over: what is done in a dialog over the preview is not done to them. */}
      {file && detailing && live?.details(file, () => setDetailing(false))}
    </Modal>
  );
}

function derivedOf(readable: ReadableFile | null): DerivedOf | null {
  return readable && { file: readable.file, source: readable.reading.source };
}

function neighbour(file: ViewedFile | undefined, derived: DerivedReader | null): Neighbour[] {
  return file && derived ? [{ file, derived }] : [];
}

/** The previous and next file, around where this one stands. */
function StepButtons({ steps: { position, count, more, toPrevious, toNext } }: { steps: Steps }) {
  return (
    <div className="flex items-center gap-1">
      <BarButton icon={iconMap.chevronLeft} aria-label="Previous file" title="Previous file" disabled={!toPrevious} onClick={() => toPrevious?.()} />
      <span className="whitespace-nowrap text-body-sm text-muted">{position} of {count}{more && '+'}</span>
      <BarButton icon={iconMap.chevronRight} aria-label="Next file" title="Next file" disabled={!toNext} onClick={() => toNext?.()} />
    </div>
  );
}

/** Whether the arrow keys mean something to what has the focus, as they seek in a player and move in a field. */
function ownsArrowKeys(target: EventTarget | null): boolean {
  return isTypingTarget(target) || target instanceof HTMLMediaElement;
}
