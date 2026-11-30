import { createContext, useContext } from 'react';
import { useMutation, useQuery, useQueryClient, type UseMutationResult, type UseQueryResult } from '@tanstack/react-query';
import { usePluginId } from '../contexts/PluginIdentity';
import { queryKeys } from '../lib/queryKeys';
import { fetchSharedDocuments } from '../services/shareService';
import { fetchFileMetadata, setPluginDocument, type PluginFileDetails, type ViewedFile } from '../services/shelfService';
import { useInvalidateShelf } from './useShelfQueries';

/** What a plugin keeps about a file. */
export interface PluginDocuments {
  /** What its reader found in the contents; null when nothing, or the file is encrypted. */
  contents: Record<string, unknown> | null;
  /** The document about the file, which the plugin writes; null when there is none. */
  file: Record<string, unknown> | null;
  /** The version of the document about the file, kept when it is removed; null when none was ever written. */
  fileVersion: number | null;
}

/** A write of the document about a file. */
export interface PluginDocumentWrite {
  /**
   * The whole of it, 64 KiB of JSON at most, nested at most 32 deep; null removes it. It must hold nothing
   * read from the file's plaintext: it is kept when the file is encrypted, and would outlive it.
   */
  document: Record<string, unknown> | null;
  /** The `fileVersion` it was made from: when another is there by now, the write fails with an `ApiError` of status 409. */
  expectedVersion: number | null;
}

/**
 * Where what plugins keep about the files drawn below is read: a shelf, of its live files, which plugins
 * also write to; or a share link, of the files it reaches, whose plugins' documents about their contents
 * alone it serves, and which takes no writes.
 */
export type DocumentsSource = { kind: 'shelf'; shelf: string } | { kind: 'share'; code: string };

/** The source of what plugins keep about a shelf's live files. */
export function shelfDocuments(shelf: string): DocumentsSource {
  return { kind: 'shelf', shelf };
}

/** The source of what is drawn below; null where nothing is kept about the files, as in the trash. */
export const DocumentsOf = createContext<DocumentsSource | null>(null);

/** What plugins keep about a file, by plugin id, as its source answers it. */
type KeptByPlugin = Readonly<Record<string, Pick<PluginFileDetails, 'contentsDocument' | 'fileDocument' | 'fileVersion'> | undefined>>;

/** How `source` is asked what plugins keep about the file `id`: nothing is, with no source, and no server is asked. */
function keptQuery(source: DocumentsSource | null, id: string): { queryKey: readonly unknown[]; queryFn: () => Promise<KeptByPlugin> } {
  if (source === null) {
    return { queryKey: queryKeys.unkeptDocuments(id), queryFn: () => Promise.resolve({}) };
  }
  if (source.kind === 'share') {
    return {
      queryKey: queryKeys.shares.documents(source.code, id),
      queryFn: async () => {
        const { contents } = await fetchSharedDocuments(source.code, id);
        return Object.fromEntries(Object.entries(contents).map(([plugin, contentsDocument]) => [plugin, { contentsDocument }]));
      },
    };
  }
  return {
    queryKey: queryKeys.shelfContents.pluginDocuments(source.shelf, id),
    queryFn: async () => (await fetchFileMetadata(source.shelf, id)).plugins ?? {},
  };
}

/**
 * What the plugin whose viewer or dialog calls this keeps about a file, from the source drawn
 * (`DocumentsOf`). Of a shelf's live file, read again when a document about a file changes on the shelf,
 * whoever changes it; what its reader finds later is there the next time it is asked for.
 */
export function usePluginDocuments(file: ViewedFile): UseQueryResult<PluginDocuments> {
  const pluginId = usePluginId();
  const source = useContext(DocumentsOf);
  return useQuery({
    ...keptQuery(source, file.id),
    // What is read from contents is not in the live updates.
    staleTime: 0,
    select: (kept) => documentsOf(file, kept[pluginId]),
  });
}

/**
 * Writes the document about a live file of the shelf drawn of the plugin whose viewer or dialog calls this;
 * whoever may write the file may. It fails for any other file.
 */
export function useSetPluginDocument(file: ViewedFile): UseMutationResult<PluginDocuments, Error, PluginDocumentWrite> {
  const pluginId = usePluginId();
  const source = useContext(DocumentsOf);
  const queryClient = useQueryClient();
  const invalidate = useInvalidateShelf();
  return useMutation({
    mutationFn: async ({ document, expectedVersion }: PluginDocumentWrite) => {
      if (source?.kind !== 'shelf') throw new Error('Nothing is kept about a file shown here.');
      const written = await setPluginDocument(source.shelf, file.id, pluginId, document, expectedVersion);

      // At once, so the next write is made from this one's version.
      queryClient.setQueryData(queryKeys.shelfContents.pluginDocuments(source.shelf, file.id), (read: KeptByPlugin | undefined) => (
        read && { ...read, [pluginId]: written }
      ));
      return documentsOf(file, written);
    },
    // Refused too: what is there by now is what to write from.
    onSettled: invalidate,
  });
}

function documentsOf(file: ViewedFile, metadata: KeptByPlugin[string]): PluginDocuments {
  return {
    // Not what was read before it was encrypted, which may still be cached.
    contents: file.encrypted ? null : metadata?.contentsDocument ?? null,
    file: metadata?.fileDocument ?? null,
    fileVersion: metadata?.fileVersion ?? null,
  };
}
