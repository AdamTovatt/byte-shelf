/** Where a previewed file stands among the files the preview goes through. */
export interface Neighbours<T> {
  /** Its place, from 1. */
  position: number;
  count: number;
  previous: T | null;
  next: T | null;
}

/** A previewed file's place among the files beside it, and the moves to those before and after it. */
export interface Steps {
  position: number;
  count: number;
  /** Whether more files follow the ones counted. */
  more: boolean;
  toPrevious: (() => void) | null;
  toNext: (() => void) | null;
}

/** Where the file `id` stands among `files`; null when it is not one of them. */
export function neighboursOf<T extends { id: string }>(files: readonly T[], id: string): Neighbours<T> | null {
  const index = files.findIndex((file) => file.id === id);
  if (index === -1) return null;
  return { position: index + 1, count: files.length, previous: files[index - 1] ?? null, next: files[index + 1] ?? null };
}
