import type { ReactNode } from 'react';
import { formatTime } from '../../lib/format';
import { Logo } from '../Logo';

interface ShareTopBarProps {
  /** The file's or folder's name. */
  title: string;
  /** What it is and who it is from. */
  subtitle: string;
  /** The page's one action, at the end. */
  action?: ReactNode;
}

/** The bar a share link's page opens with: what is shared and from where, and nothing of the app's own. */
export function ShareTopBar({ title, subtitle, action }: ShareTopBarProps) {
  return (
    <header className="flex items-center gap-3 border-b border-border bg-panel px-4 py-3">
      <Logo className="h-8 w-8 shrink-0 rounded-lg" />
      <div className="min-w-0 flex-1">
        <h1 className="truncate text-body-lg font-semibold text-fg">{title}</h1>
        <p className="truncate text-body-sm text-muted">{subtitle}</p>
      </div>
      {action}
    </header>
  );
}

/** The line at the foot of a share link's page: when the link stops working. */
export function ShareExpiry({ expiresAt }: { expiresAt: string }) {
  return <p className="px-4 py-3 text-center text-body-xs text-muted">This link works until {formatTime(expiresAt)}.</p>;
}

/** A share link's page that shows no file or folder: why, as the server says, such as that the link has run out. */
export function ShareMessage({ message }: { message: string }) {
  return (
    <div className="flex min-h-dvh flex-col items-center justify-center gap-4 bg-canvas p-6 text-center text-fg">
      <Logo className="h-12 w-12 rounded-xl" />
      <p className="max-w-md text-body-md">{message}</p>
    </div>
  );
}
