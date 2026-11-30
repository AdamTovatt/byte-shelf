import { useQuery } from '@tanstack/react-query';
import { queryKeys } from '../lib/queryKeys';
import { fetchShare, fetchSharedFolder, fetchSharedPlugins } from '../services/shareService';

/**
 * What a share link shares. Asked once: a link that has run out or was revoked stays so, and one whose
 * file is in the trash for now answers again when the page is reloaded.
 */
export function useShare(code: string) {
  return useQuery({ queryKey: queryKeys.shares.share(code), queryFn: () => fetchShare(code), retry: false });
}

/** A folder link's folder at `path` below the shared folder. */
export function useSharedFolder(code: string, path: string, enabled: boolean) {
  return useQuery({ queryKey: queryKeys.shares.folder(code, path), queryFn: () => fetchSharedFolder(code, path), enabled, retry: false });
}

/** The plugins' parts in the web UI, through a share link. */
export function useSharedPlugins(code: string) {
  return useQuery({ queryKey: queryKeys.shares.plugins(code), queryFn: () => fetchSharedPlugins(code) });
}
