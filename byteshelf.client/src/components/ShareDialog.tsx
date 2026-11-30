import { useState } from 'react';
import { ButtonGroup, cn } from '../ui';
import { formatTime } from '../lib/format';
import type { ShareLinkOptions, ShareOpens } from '../services/linkService';
import type { Entry } from '../services/shelfService';
import { FormDialog } from './FormDialog';

/** How long a link the dialog makes works, in minutes, by what it offers. */
const LIFETIMES = { hour: 60, day: 24 * 60, week: 7 * 24 * 60 } as const;
type Lifetime = keyof typeof LIFETIMES;

const LIFETIME_OPTIONS: { value: Lifetime; label: string }[] = [
  { value: 'hour', label: '1 hour' },
  { value: 'day', label: '1 day' },
  { value: 'week', label: '7 days' },
];

const OPENS_OPTIONS: { value: ShareOpens; label: string; explanation: string }[] = [
  { value: 'page', label: 'Page in ByteShelf', explanation: 'Shows the file in a page, with a Download button.' },
  { value: 'file', label: 'Just the file', explanation: 'Opens the file itself, as the browser shows or saves it.' },
];

export interface ShareDialogProps {
  /** What is shared: a file, which may open as a page or as itself, or a folder, whose link is always a page. */
  entry: Entry;
  onClose: () => void;
  /**
   * Makes the link and copies it. Called in the click or the Enter that asked for it, so that the copy may
   * start in that gesture, as a browser asks.
   */
  onShare: (options: ShareLinkOptions) => void;
}

/** Asks how a link to a file or folder opens and how long it works, then makes it and copies it. */
export function ShareDialog({ entry, onClose, onShare }: ShareDialogProps) {
  const [opens, setOpens] = useState<ShareOpens>('page');
  const [lifetime, setLifetime] = useState<Lifetime>('day');
  // From when it was opened, near enough to when the link is made to tell the minute it runs out.
  const [openedAt] = useState(() => Date.now());
  const isFile = entry.kind === 'file';
  const until = new Date(openedAt + LIFETIMES[lifetime] * 60_000).toISOString();

  function share(): void {
    onShare({ opens: isFile ? opens : 'page', expiresInMinutes: LIFETIMES[lifetime] });
    onClose();
  }

  return (
    <FormDialog open title={`Share ${entry.value.name}`} onClose={onClose} onSubmit={share} submitLabel="Copy link">
      {isFile && (
        <fieldset className="space-y-2">
          <legend className="mb-2 text-body-md font-medium text-fg">Opens as</legend>
          {OPENS_OPTIONS.map((option) => (
            <label
              key={option.value}
              className={cn(
                'flex cursor-pointer items-start gap-3 rounded-lg border p-3 transition-colors',
                opens === option.value ? 'border-selected bg-selected/10' : 'border-border hover:bg-row-hover',
              )}
            >
              <input
                type="radio"
                name="opens"
                value={option.value}
                checked={opens === option.value}
                onChange={() => setOpens(option.value)}
                className="mt-1 accent-selected"
              />
              <span className="flex flex-col">
                <span className="text-body-md font-medium text-fg">{option.label}</span>
                <span className="text-body-sm text-muted">{option.explanation}</span>
              </span>
            </label>
          ))}
        </fieldset>
      )}
      <div className="space-y-2">
        <div className="text-body-md font-medium text-fg">Works for</div>
        <ButtonGroup options={LIFETIME_OPTIONS} value={lifetime} onChange={setLifetime} ariaLabel="Works for" />
        <p className="text-body-sm text-muted">
          Anyone with the link can open it until {formatTime(until)}, or until it is revoked under the shelf's Links.
        </p>
      </div>
    </FormDialog>
  );
}
