import { useMemo } from 'react';
import { Link, generatePath, useSearchParams } from 'react-router-dom';
import { ROUTES } from '../../lib/routes';
import { Breadcrumbs, IconButton, Spinner, cn, getErrorMessage, iconMap, PAGE_CONTENT_WIDTH, type BreadcrumbItem } from '../../ui';
import { useCloseWhenGone, usePreviewParam } from '../../hooks/usePreviewParam';
import { useSharedFolder } from '../../hooks/useShareQueries';
import { formatBytes } from '../../lib/format';
import type { ContentSource } from '../../services/contentService';
import { asShelfFile, sharedReadable, type Share, type SharedFile, type SharedFolderListing } from '../../services/shareService';
import { openable } from '../../services/fileReading';
import { FileThumbnail } from '../FileThumbnail';
import { FolderIcon } from '../FolderIcon';
import { RowIcon } from '../RowIcon';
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
 * working. A click on a file shows it in the app's preview, which offers nothing but viewing and saving it. A
 * typed folder is listed as any other: its plugin's view of it is the app's alone.
 */
export function SharedFolderView({ code, share, source }: SharedFolderViewProps) {
  const [params] = useSearchParams();
  const path = params.get(PATH_PARAM) ?? '/';
  const { data: listing, error, isLoading } = useSharedFolder(code, path, true);
  const preview = usePreviewParam();
  const previewedFile = listing?.files.find((file) => file.id === preview.id) ?? null;
  const previewed = useMemo(() => previewedFile && sharedReadable(previewedFile, source), [previewedFile, source]);
  useCloseWhenGone(preview.id !== null && listing !== undefined && previewedFile === null, preview.close);

  return (
    <div className="flex min-h-dvh flex-col bg-canvas text-fg">
      <ShareTopBar title={share.name} subtitle="A folder shared with you from ByteShelf" />
      <main className={cn('mx-auto flex w-full flex-1 flex-col gap-3 p-4', PAGE_CONTENT_WIDTH)}>
        <Breadcrumbs items={crumbs(code, share.name, path)} size="md" />
        {isLoading ? (
          <div className="flex justify-center py-8"><Spinner /></div>
        ) : listing ? (
          <Rows listing={listing} source={source} linkTo={(folder) => folderAddress(code, folder)} onOpen={(file) => preview.open(file.id)} />
        ) : (
          <p className="py-8 text-center text-body-md text-muted">{getErrorMessage(error, 'Could not read this folder.')}</p>
        )}
      </main>
      <ShareExpiry expiresAt={share.expiresAt} />
      {preview.id !== null && (
        <FilePreview previewed={previewed} error={null} steps={null} previous={null} next={null} onClose={preview.close} asksPassword={false} />
      )}
    </div>
  );
}

interface RowsProps {
  listing: SharedFolderListing;
  source: ContentSource;
  linkTo: (path: string) => string;
  onOpen: (file: SharedFile) => void;
}

/** One list of the folder's folders, then its files. */
function Rows({ listing, source, linkTo, onOpen }: RowsProps) {
  if (listing.folders.length === 0 && listing.files.length === 0) {
    return <p className="py-8 text-center text-body-md text-muted">This folder is empty.</p>;
  }

  return (
    <ul className="divide-y divide-border rounded-lg border border-border bg-panel">
      {listing.folders.map((folder) => (
        <li key={folder.path} className={FILE_ROW.row}>
          <Link to={linkTo(folder.path)} className={cn(FILE_ROW.main, 'hover:bg-row-hover')}>
            <RowIcon><FolderIcon type={null} size={18} className="text-muted" /></RowIcon>
            <span className={FILE_ROW.name}>{folder.name}</span>
            <span className={FILE_ROW.size}>{folder.itemCount === 1 ? '1 item' : `${folder.itemCount} items`}</span>
          </Link>
          {/* As wide as a file's download button, so the counts line up with the sizes. */}
          <span aria-hidden className="size-6 shrink-0" />
        </li>
      ))}
      {listing.files.map((file) => (
        <li key={file.id} className={FILE_ROW.row}>
          <button type="button" onClick={() => onOpen(file)} className={cn(FILE_ROW.main, 'text-left hover:bg-row-hover')}>
            <FileThumbnail file={asShelfFile(file)} source={source} />
            <span className={FILE_ROW.name}>{file.name}</span>
            <span className={FILE_ROW.size}>{formatBytes(file.sizeBytes)}</span>
          </button>
          <IconButton
            variant="ghost"
            size="sm"
            icon={iconMap.download}
            aria-label={`Download ${file.name}`}
            title="Download"
            onClick={() => void saveFiles([openable(sharedReadable(file, source))])}
          />
        </li>
      ))}
    </ul>
  );
}

/** The crumbs from the shared folder, by its name, down to the folder at `path` below it. */
function crumbs(code: string, name: string, path: string): BreadcrumbItem[] {
  const names = path.split('/').filter(Boolean);
  return [
    { key: '/', label: name, to: folderAddress(code, '/') },
    ...names.map((each, index) => {
      const below = `/${names.slice(0, index + 1).join('/')}`;
      return { key: below, label: each, to: index === names.length - 1 ? null : folderAddress(code, below) };
    }),
  ];
}

/** The page's address showing the folder at `path` below the shared one. */
function folderAddress(code: string, path: string): string {
  const base = generatePath(ROUTES.SHARE, { code });
  return path === '/' ? base : `${base}?${new URLSearchParams({ [PATH_PARAM]: path })}`;
}
