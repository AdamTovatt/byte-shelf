import { useMemo } from 'react';
import { generatePath, useSearchParams } from 'react-router-dom';
import { ROUTES } from '../../lib/routes';
import { Breadcrumbs, EmptyState, IconButton, Spinner, cn, iconMap, PAGE_CONTENT_WIDTH, type BreadcrumbItem } from '../../ui';
import { useCloseWhenGone, usePreviewParam } from '../../hooks/usePreviewParam';
import { usePreviewSteps } from '../../hooks/usePreviewSteps';
import { useSharedFolder } from '../../hooks/useShareQueries';
import { formatBytes } from '../../lib/format';
import { pathSegments } from '../../lib/shelfPaths';
import type { ContentSource } from '../../services/contentService';
import { asViewedFile, sharedReading, type Share, type SharedFolder } from '../../services/shareService';
import { openable, type FileReading } from '../../services/fileReading';
import type { ViewedFile } from '../../services/shelfService';
import { CardList } from '../CardList';
import { EntryRow } from '../EntryRow';
import { LoadError } from '../LoadError';
import { saveFiles } from '../fileOpening';
import { FILE_ROW } from '../fileRowLayout';
import { FilePreview } from '../preview/FilePreview';
import { ShareExpiry, ShareTopBar } from './ShareChrome';

/** The query parameter naming the folder shown, below the shared one. */
const PATH_PARAM = 'path';

interface SharedFolderViewProps {
  code: string;
  share: Share;
  /** The link's files (`sharedContent`). */
  source: ContentSource;
}

/**
 * A folder link's page: the folder's name, crumbs from the shared folder down to the one shown, its folders
 * with how many items each holds and its files with their sizes and a download each, and when the link stops
 * working. A click on a file shows it in the app's preview, which offers nothing but viewing and saving it and
 * steps through the folder's files a viewer takes, as a shelf's does; a file no viewer takes opens in a new tab
 * instead. A typed folder is listed as any other: its plugin's view of it is the app's alone.
 */
export function SharedFolderView({ code, share, source }: SharedFolderViewProps) {
  const [params] = useSearchParams();
  const path = params.get(PATH_PARAM) ?? '/';
  const { data: listing, error, isLoading } = useSharedFolder(code, path, true);
  const reading = useMemo(() => sharedReading(source), [source]);
  const shown = useMemo(() => ({ files: listing?.files.map(asViewedFile) ?? [] }), [listing]);
  const preview = usePreviewParam();
  const { steps, previous, next, showsInPreview, open } = usePreviewSteps(preview, shown, reading);
  const previewedFile = shown.files.find((file) => file.id === preview.id) ?? null;
  const previewed = useMemo(() => previewedFile && { file: previewedFile, reading }, [previewedFile, reading]);
  useCloseWhenGone(preview.id !== null && listing !== undefined && previewedFile === null, preview.close);

  return (
    <div className="flex min-h-dvh flex-col bg-canvas text-fg">
      <ShareTopBar title={share.name} subtitle="A folder shared with you from ByteShelf" />
      <main className={cn('mx-auto flex w-full flex-1 flex-col gap-3 p-4', PAGE_CONTENT_WIDTH)}>
        <Breadcrumbs items={crumbs(code, share.name, path)} size="md" />
        {isLoading && <div className="flex justify-center py-8"><Spinner /></div>}
        <LoadError error={error} failure="Could not read this folder." />
        {listing && (
          <Rows
            folders={listing.folders}
            files={shown.files}
            reading={reading}
            linkTo={(folder) => folderAddress(code, folder)}
            showsInPreview={showsInPreview}
            onOpen={open}
          />
        )}
      </main>
      <ShareExpiry expiresAt={share.expiresAt} />
      {preview.id !== null && (
        // A folder that could not be read says so over the page too, rather than loading its file for ever.
        <FilePreview previewed={previewed} error={error} steps={steps} previous={previous} next={next} onClose={preview.close} asksPassword={false} />
      )}
    </div>
  );
}

interface RowsProps {
  folders: SharedFolder[];
  files: ViewedFile[];
  /** What reads the link's files. */
  reading: FileReading;
  linkTo: (path: string) => string;
  showsInPreview: (file: ViewedFile) => boolean;
  onOpen: (file: ViewedFile) => void;
}

/**
 * One list of the folder's folders, with what each holds, then its files, with their sizes and a download
 * each, in the rows a shelf's listing has.
 */
function Rows({ folders, files, reading, linkTo, showsInPreview, onOpen }: RowsProps) {
  const { source } = reading;
  if (folders.length === 0 && files.length === 0) return <EmptyState message="This folder is empty." />;

  return (
    <CardList className="overflow-hidden">
      {folders.map((folder) => (
        <EntryRow
          key={folder.path}
          source={source}
          entry={{ kind: 'directory', value: { name: folder.name, encrypted: false } }}
          href={linkTo(folder.path)}
          facts={<span className={FILE_ROW.size}>{folder.itemCount === 1 ? '1 item' : `${folder.itemCount} items`}</span>}
          actions={<span aria-hidden className={FILE_ROW.action} />}
        />
      ))}
      {files.map((file) => (
        <EntryRow
          key={file.id}
          source={source}
          entry={{ kind: 'file', value: file }}
          opensIn={showsInPreview(file) ? 'preview' : 'tab'}
          onOpen={() => onOpen(file)}
          facts={<span className={FILE_ROW.size}>{formatBytes(file.sizeBytes)}</span>}
          actions={(
            <IconButton
              variant="ghost"
              size="sm"
              icon={iconMap.download}
              aria-label={`Download ${file.name}`}
              title="Download"
              className={FILE_ROW.action}
              onClick={() => void saveFiles([openable({ file, reading })])}
            />
          )}
        />
      ))}
    </CardList>
  );
}

/** The crumbs from the shared folder, by its name, down to the folder at `path` below it. */
function crumbs(code: string, name: string, path: string): BreadcrumbItem[] {
  const below = pathSegments(path);
  return [
    { key: '/', label: name, to: folderAddress(code, '/') },
    ...below.map((each, index) => ({ key: each.path, label: each.name, to: index === below.length - 1 ? null : folderAddress(code, each.path) })),
  ];
}

/** The page's address showing the folder at `path` below the shared one. */
function folderAddress(code: string, path: string): string {
  const base = generatePath(ROUTES.SHARE, { code });
  return path === '/' ? base : `${base}?${new URLSearchParams({ [PATH_PARAM]: path })}`;
}
