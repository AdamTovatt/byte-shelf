import type { components } from '../types/api';

export type FileReaction = components['schemas']['FileReaction'];
export type ReactionCount = components['schemas']['ReactionCount'];
export type GivenReaction = components['schemas']['GivenReaction'];

/** A kind of reaction as it is shown: its emoji, and what it is called beside it. */
export interface ReactionKind {
  reaction: FileReaction;
  emoji: string;
  label: string;
}

/** How each kind is shown, one entry per kind the server has, in its order, which is the order a file's are shown in. */
const SHOWN: Record<FileReaction, Omit<ReactionKind, 'reaction'>> = {
  love: { emoji: '❤️', label: 'Love' },
  good: { emoji: '👍', label: 'Good' },
  bad: { emoji: '👎', label: 'Bad' },
  funny: { emoji: '😂', label: 'Funny' },
  toLookAt: { emoji: '👀', label: 'To look at' },
  done: { emoji: '✅', label: 'Done' },
};

/** Every kind of reaction, in order. */
export const REACTIONS: readonly ReactionKind[] = (Object.keys(SHOWN) as FileReaction[]).map((reaction) => ({ reaction, ...SHOWN[reaction] }));

/** How `reaction` is shown. */
export function reactionKind(reaction: FileReaction): ReactionKind {
  return { reaction, ...SHOWN[reaction] };
}

/** The counts the reactions `given` to a file make, each kind given in order, marked when one was the reader's. */
export function countsOf(given: readonly GivenReaction[]): ReactionCount[] {
  return REACTIONS.flatMap(({ reaction }) => {
    const ofKind = given.filter((each) => each.reaction === reaction);
    return ofKind.length === 0 ? [] : [{ reaction, count: ofKind.length, mine: ofKind.some((each) => each.mine) }];
  });
}

/** Who gave a reaction, as the reader sees them: its giver's name, else a user or a key, with "you" for their own. */
export function reactorName(given: GivenReaction): string {
  const name = given.reactorName ?? (given.reactorKind === 'key' ? 'A key' : 'A user');
  return given.mine ? `${name} (you)` : name;
}

/** The kinds among `counts` the reader gave. */
export function mineOf(counts: readonly ReactionCount[] | null | undefined): ReadonlySet<FileReaction> {
  return new Set((counts ?? []).filter((count) => count.mine).map((count) => count.reaction));
}
