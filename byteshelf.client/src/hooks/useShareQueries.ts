import { useQuery } from '@tanstack/react-query';
import { unlessNotThere } from '../lib/queryClient';
import type { DocumentsSource } from '../lib/plugins/documentsSource';
import { queryKeys } from '../lib/queryKeys';
import { fetchShare, fetchSharedDocuments, fetchSharedFolder, fetchSharedPlugins } from '../services/shareService';

// Each asked again after a failure, as any query is, but not once the server said it is not there: a link that
// has run out or was revoked stays so, and one whose file is in the trash for now answers again when the page is
// reloaded.

/** What a share link shares. */
export function useShare(code: string) {
  return useQuery({ queryKey: queryKeys.shares.share(code), queryFn: () => fetchShare(code), retry: unlessNotThere });
}

/** A folder link's folder at `path` below the shared folder. */
export function useSharedFolder(code: string, path: string, enabled: boolean) {
  return useQuery({ queryKey: queryKeys.shares.folder(code, path), queryFn: () => fetchSharedFolder(code, path), enabled, retry: unlessNotThere });
}

/** The plugins' parts in the web UI, through a share link. */
export function useSharedPlugins(code: string) {
  return useQuery({ queryKey: queryKeys.shares.plugins(code), queryFn: () => fetchSharedPlugins(code), retry: unlessNotThere });
}

/**
 * What plugins found in the contents of the files a share link reaches, read through it: their documents about
 * the contents alone, which is all it serves, and nothing written.
 */
export function shareDocuments(code: string): DocumentsSource {
  return {
    key: (id) => queryKeys.shares.documents(code, id),
    read: async (id) => {
      const { contents } = await fetchSharedDocuments(code, id);
      return Object.fromEntries(Object.entries(contents).map(([plugin, contentsDocument]) => [plugin, { contentsDocument }]));
    },
  };
}
