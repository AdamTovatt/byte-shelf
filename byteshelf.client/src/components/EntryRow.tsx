import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { Icon, cn, iconMap } from '../ui';
import type { SelectionClickModifiers } from '../hooks/useSelection';
import type { FolderType } from '../lib/plugins/folderType';
import type { ContentSource } from '../services/contentService';
import type { ViewedFile } from '../services/shelfService';
import { FileThumbnail } from './FileThumbnail';
import { FolderIcon } from './FolderIcon';
import { RowIcon } from './RowIcon';
import { FILE_ROW } from './fileRowLayout';

/** What a row lists, a shelf's entry or what a share link reaches: a file, or a folder by its name. */
export type ListedEntry =
  | { kind: 'file'; value: ViewedFile }
  | { kind: 'directory'; value: { name: string; encrypted: boolean } };

/** How a row takes part in its listing's selection. */
export interface RowSelection {
  selected: boolean;
  onSelectClick: (modifiers: SelectionClickModifiers) => void;
  onToggle: () => void;
}

interface EntryRowParts {
  source: ContentSource;
  entry: ListedEntry;
  /** What the row is called: the name, unless a search shows the path from the folder. */
  label?: string;
  /** For a file: where it opens, over the page or in a tab of its own; over the page when not given. */
  opensIn?: 'preview' | 'tab';
  /** For a folder: its type, whose icon it shows; a plain one when not given. */
  type?: FolderType | null;
  /** For a folder: fetch what it holds ahead, as the pointer or focus reaches the row. */
  onPrefetch?: () => void;
  /** What is said of it at the end of its main part, as a file's size; nothing when null. */
  facts: ReactNode;
  /** Controls of its own between its main part and its actions, as a file's reactions; none when not given. */
  reactions?: ReactNode;
  /** Its actions after its main part: a menu of them, or a button. */
  actions: ReactNode;
}

/** How a row opens: by `onOpen`, selecting on a click when it takes part in a selection; or as a link to `href`. */
type EntryRowOpening =
  | { onOpen: () => void; selection?: RowSelection; href?: never }
  | { href: string; onOpen?: never; selection?: never };

type EntryRowProps = EntryRowParts & EntryRowOpening;

/**
 * One row of a listing, wherever it lists from: a file's thumbnail or a folder's icon, its name, whether it is
 * encrypted, what is said of it, its reactions, and its actions, which its listing gives.
 */
export function EntryRow({ source, entry, label, selection, opensIn = 'preview', type = null, onOpen, href, onPrefetch, facts, reactions, actions }: EntryRowProps) {
  const isFile = entry.kind === 'file';
  const name = entry.value.name;
  const selected = selection?.selected ?? false;
  const openName = isFile ? `Open ${name}${opensIn === 'tab' ? ' in a new tab' : ''}` : `Open the folder ${name}`;
  const main = (
    <>
      {isFile
        ? <FileThumbnail file={entry.value} source={source} />
        : <RowIcon><FolderIcon type={type} size={18} className="text-muted" /></RowIcon>}
      <span className={FILE_ROW.name}>{label ?? name}</span>
      {entry.value.encrypted && <Icon icon={iconMap.lock} size={14} className="shrink-0 text-muted" aria-label="Encrypted" />}
      {facts}
    </>
  );

  // A selected row takes a translucent wash of the selection blue behind its usual text, so the text
  // keeps its colours, and `data-active` lets its list hide the lines beside it.
  return (
    <div
      data-selectable-row={selection ? true : undefined}
      data-active={selected || undefined}
      className={cn(FILE_ROW.row, 'transition-colors', selected ? 'bg-selected/15 hover:bg-selected/20' : 'hover:bg-row-hover')}
    >
      {href !== undefined ? (
        // A link, so it opens in a tab of its own too, and its address can be copied.
        <Link to={href} onPointerEnter={onPrefetch} onFocus={onPrefetch} aria-label={openName} className={cn(FILE_ROW.main, 'select-none text-left')}>
          {main}
        </Link>
      ) : (
        <button
          type="button"
          onClick={selection ? (event) => selection.onSelectClick({ shiftKey: event.shiftKey, metaKey: event.metaKey, ctrlKey: event.ctrlKey }) : onOpen}
          onDoubleClick={selection ? onOpen : undefined}
          onPointerEnter={onPrefetch}
          onFocus={onPrefetch}
          // Enter opens, as a double-click does, and Space toggles the row; both stop the button's own
          // click, which would select the row alone.
          onKeyDown={selection ? (event) => {
            if (event.key === 'Enter') {
              event.preventDefault();
              onOpen();
            } else if (event.key === ' ') {
              event.preventDefault();
              selection.onToggle();
            }
          } : undefined}
          title={selection ? `${openName}: double-click or press Enter` : isFile && opensIn === 'tab' ? 'Opens in a new tab' : undefined}
          aria-label={selection ? label ?? name : openName}
          aria-pressed={selection ? selected : undefined}
          className={cn(FILE_ROW.main, 'select-none text-left')}
        >
          {main}
        </button>
      )}
      {reactions}
      {actions}
    </div>
  );
}
