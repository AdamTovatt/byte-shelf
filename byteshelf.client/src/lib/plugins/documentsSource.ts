import { queryKeys } from '../queryKeys';
import { fetchFileMetadata, setPluginDocument, type PluginFileDetails } from '../../services/shelfService';

/** What one plugin keeps about a file, as a source answers it. */
export type KeptDocuments = Pick<PluginFileDetails, 'contentsDocument' | 'fileDocument' | 'fileVersion'>;

/** What plugins keep about a file, by plugin id. */
export type KeptByPlugin = Readonly<Record<string, KeptDocuments | undefined>>;

/**
 * Where what plugins keep about the files drawn is read, and written where it may be: each kind of place
 * (`shelfDocuments`, a share link's, `NO_DOCUMENTS`) says how.
 */
export interface DocumentsSource {
  /** The query key what it answers about the file `id` is kept under. */
  key: (id: string) => readonly unknown[];
  read: (id: string) => Promise<KeptByPlugin>;
  /** Writes a plugin's document about the file `id`; absent where nothing is written. */
  write?: (id: string, pluginId: string, document: Record<string, unknown> | null, expectedVersion: number | null) => Promise<KeptDocuments>;
}

/** Where nothing is kept about the files, as in the trash: nothing is read, and no server is asked. */
export const NO_DOCUMENTS: DocumentsSource = {
  key: (id) => queryKeys.unkeptDocuments(id),
  read: () => Promise.resolve({}),
};

/** A shelf's live files, which plugins keep both documents about, and write the one about a file to. */
export function shelfDocuments(shelf: string): DocumentsSource {
  return {
    key: (id) => queryKeys.shelfContents.pluginDocuments(shelf, id),
    read: async (id) => (await fetchFileMetadata(shelf, id)).plugins ?? {},
    write: (id, pluginId, document, expectedVersion) => setPluginDocument(shelf, id, pluginId, document, expectedVersion),
  };
}
