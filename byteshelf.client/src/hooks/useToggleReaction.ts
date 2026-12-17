import { useCallback } from 'react';
import { runOrToastNamed } from '../components/nameToasts';
import type { ToggleReaction } from '../components/ReactionChips';
import type { ShelfFile } from '../services/shelfService';
import { useSetReaction } from './useShelfQueries';

/**
 * What gives or takes back the reader's reactions to a file on `shelf`, from a chip or a picker: a refusal shows
 * as a toast naming the file. The listing and the file's reactions refresh once it is done.
 */
export function useToggleReaction(shelf: string): (file: Pick<ShelfFile, 'name' | 'path'>) => ToggleReaction {
  const { mutateAsync } = useSetReaction(shelf);
  return useCallback(
    (file) => (reaction, given) => void runOrToastNamed(
      () => mutateAsync({ path: file.path, reaction, given }),
      given ? 'Could not react to' : 'Could not take back the reaction to',
      file.name,
    ),
    [mutateAsync],
  );
}
