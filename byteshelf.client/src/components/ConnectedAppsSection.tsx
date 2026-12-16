import { useState } from 'react';
import { IconButton, iconMap } from '../ui';
import { CardList } from './CardList';
import { FormDialog } from './FormDialog';
import { LoadError } from './LoadError';
import { SectionTitle } from './SectionTitle';
import { useConnectedApps, useEndConnection } from '../hooks/useConnectionQueries';
import { useSubmit } from '../hooks/useSubmit';
import { keyPermissionLabel } from '../lib/access';
import { formatDate, formatTime } from '../lib/format';
import type { ConnectedApp } from '../services/connectionService';

/** The apps the signed-in user let reach their shelves through OAuth, in their settings: what each reaches, and disconnecting one. */
export function ConnectedAppsSection() {
  const { data, error } = useConnectedApps();
  const [ending, setEnding] = useState<ConnectedApp | null>(null);

  return (
    <section className="space-y-4">
      <SectionTitle description="Apps, such as AI assistants, you let reach your shelves over MCP. Each reaches only the shelves you picked for it, and never does more than you may.">
        Connected apps
      </SectionTitle>
      <LoadError error={error} failure="Could not load the connected apps" />
      {data && data.length === 0 && <p className="text-body-md text-muted">No apps are connected.</p>}
      {data && data.length > 0 && (
        <CardList>
          {data.map((app) => (
            <div key={app.id} className="flex items-center gap-3 px-4 py-3">
              <div className="min-w-0 flex-1">
                <div className="truncate text-body-md text-fg">{app.name}</div>
                <div className="text-body-sm text-muted">
                  {app.shelves.map((shelf) => `${shelf.shelf}: ${keyPermissionLabel(shelf.permission)}`).join(' · ')}
                </div>
                <div className="text-body-sm text-muted">
                  Approved {formatDate(app.approvedAt)} · last used {formatTime(app.lastUsedAt)}
                </div>
              </div>
              <IconButton variant="ghost" size="sm" icon={iconMap.delete} aria-label={`Disconnect ${app.name}`} onClick={() => setEnding(app)} />
            </div>
          ))}
        </CardList>
      )}
      {ending && <DisconnectDialog app={ending} onClose={() => setEnding(null)} />}
    </section>
  );
}

function DisconnectDialog({ app, onClose }: { app: ConnectedApp; onClose: () => void }) {
  const endConnection = useEndConnection();
  const { error, submit } = useSubmit('Could not disconnect the app');

  return (
    <FormDialog
      open
      title={`Disconnect ${app.name}?`}
      onClose={onClose}
      onSubmit={() => void submit(() => endConnection.mutateAsync(app.id), onClose)}
      submitLabel="Disconnect"
      submitVariant="danger"
      submitting={endConnection.isPending}
      error={error}
    >
      <p className="text-body-md text-fg">It stops reaching your shelves at once, and the links it made stop working. To connect it again, you approve it again.</p>
    </FormDialog>
  );
}
