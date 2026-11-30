import { useMemo } from 'react';
import { useParams } from 'react-router-dom';
import { Spinner, getErrorMessage } from '../ui';
import { ShareMessage } from '../components/share/ShareChrome';
import { SharedFileView } from '../components/share/SharedFileView';
import { SharedFolderView } from '../components/share/SharedFolderView';
import { PluginListOf, useLoadPlugins, type PluginList } from '../hooks/usePluginHost';
import { useShare, useSharedPlugins } from '../hooks/useShareQueries';
import { sharedContent } from '../services/contentService';

/**
 * A share link's page, `/s/{code}`, which needs no sign-in: the file or the folder the link shares, read
 * through it alone, with the plugins' viewers its own list names, which tells no plugin's version. Nothing of
 * the app's own is shown, nor any action but viewing and saving.
 */
export function SharePage() {
  const { code = '' } = useParams();
  const { data, isError } = useSharedPlugins(code);
  const plugins = useMemo<PluginList>(() => ({ plugins: data, isError }), [data, isError]);
  return (
    <PluginListOf.Provider value={plugins}>
      <Shared code={code} />
    </PluginListOf.Provider>
  );
}

function Shared({ code }: { code: string }) {
  useLoadPlugins(true);
  const { data: share, error, isLoading } = useShare(code);
  const source = useMemo(() => sharedContent(code), [code]);

  if (isLoading) {
    return <div className="flex min-h-dvh items-center justify-center bg-canvas"><Spinner /></div>;
  }
  if (!share) return <ShareMessage message={getErrorMessage(error, 'Could not open this link.')} />;
  if (share.entry === 'file' && share.file) return <SharedFileView share={share} file={share.file} source={source} />;
  return <SharedFolderView code={code} share={share} source={source} />;
}
