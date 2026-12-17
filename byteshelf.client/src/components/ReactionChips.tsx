import { cn } from '../ui';
import { useDropdownClose } from '../ui/components/ui/dropdownClose';
import { REACTIONS, reactionKind, type FileReaction, type ReactionCount, type ReactionKind } from '../lib/reactions';

/** Gives the reader's reaction of a kind to a file, or takes it back. */
export type ToggleReaction = (reaction: FileReaction, given: boolean) => void;

interface ReactionChipsProps {
  /** The kinds given, in order, with how many gave each and whether the reader did. */
  counts: readonly ReactionCount[];
  onToggle: ToggleReaction;
  className?: string;
}

/**
 * A file's reactions as small chips, each its emoji and how many gave it, tinted where the reader gave it too;
 * a click gives the reader's own of that kind, or takes it back. Nothing for a file with none.
 */
export function ReactionChips({ counts, onToggle, className }: ReactionChipsProps) {
  if (counts.length === 0) return null;
  return (
    <span role="group" aria-label="Reactions" className={cn('flex shrink-0 items-center gap-1', className)}>
      {counts.map(({ reaction, count, mine }) => {
        const { emoji, label } = reactionKind(reaction);
        return (
          <button
            key={reaction}
            type="button"
            aria-pressed={mine}
            aria-label={`${label}: ${count}`}
            title={mine ? `${label}: take yours back` : `${label}: add yours`}
            onClick={() => onToggle(reaction, !mine)}
            className={cn(
              'flex h-6 items-center gap-1 rounded-full border px-1.5 text-body-sm tabular-nums transition-colors',
              mine ? 'border-selected bg-selected/15 text-fg hover:bg-selected/25' : 'border-border text-muted hover:bg-row-hover hover:text-fg',
            )}
          >
            <span aria-hidden="true">{emoji}</span>
            {count}
          </button>
        );
      })}
    </span>
  );
}

interface ReactionRowProps {
  /** The group's name, as a screen reader says it. */
  label: string;
  /** Whether a kind shows pressed. */
  pressed: (reaction: FileReaction) => boolean;
  onPick: (reaction: FileReaction) => void;
  /** A kind's button's name, as a screen reader says it; the kind's label unless given. */
  nameOf?: (kind: ReactionKind) => string;
  /** A kind's button's tooltip, pressed or not; the kind's label unless given. */
  titleOf?: (kind: ReactionKind, pressed: boolean) => string;
  className?: string;
}

/** Every kind of reaction as a row of emoji buttons, those pressed tinted: what the picker and the search filter draw. */
export function ReactionRow({ label, pressed, onPick, nameOf = (kind) => kind.label, titleOf = (kind) => kind.label, className }: ReactionRowProps) {
  return (
    <div role="group" aria-label={label} className={cn('flex items-center justify-between gap-0.5', className)}>
      {REACTIONS.map((kind) => {
        const on = pressed(kind.reaction);
        return (
          <button
            key={kind.reaction}
            type="button"
            aria-pressed={on}
            aria-label={nameOf(kind)}
            title={titleOf(kind, on)}
            onClick={() => onPick(kind.reaction)}
            className={cn('flex size-8 items-center justify-center rounded-lg text-body-md transition-colors hover:bg-row-hover', on && 'bg-selected/15')}
          >
            <span aria-hidden="true">{kind.emoji}</span>
          </button>
        );
      })}
    </div>
  );
}

interface ReactionPickerProps {
  /** The kinds the reader gave already, which the picker shows pressed and takes back. */
  mine: ReadonlySet<FileReaction>;
  onToggle: ToggleReaction;
  /** Its width where it is not a menu's row, which it fills. */
  className?: string;
}

/**
 * Every kind of reaction as a row of emoji buttons, for a file's menu: one the reader has not given gives it,
 * one they have takes it back. Picking one closes the menu around it.
 */
export function ReactionPicker({ mine, onToggle, className }: ReactionPickerProps) {
  const close = useDropdownClose();
  return (
    <ReactionRow
      label="React"
      pressed={(reaction) => mine.has(reaction)}
      onPick={(reaction) => {
        close?.();
        onToggle(reaction, !mine.has(reaction));
      }}
      titleOf={(kind, given) => (given ? `${kind.label}: take yours back` : kind.label)}
      className={cn('px-1 pb-1', className)}
    />
  );
}
