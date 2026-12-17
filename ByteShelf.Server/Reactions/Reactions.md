# Reactions

A reaction marks a file with one of six kinds (`FileReaction`): `love` ❤️, `good` 👍, `bad` 👎, `funny` 😂,
`toLookAt` 👀 (worth a look later) and `done` ✅ (dealt with). It is never text. Each reactor gives each kind to a
file at most once, so a reaction is the file, the reactor and the kind.

## Who reacts

A reactor is a user or a shelf key: the caller's `ShelfCallerReference`, stored as the typed columns `user_id`
and `shelf_key_id` (`CallerColumns`), exactly one of them set, each a foreign key that cascades. Reading the
shelf is enough to react (`ShelfOperation.Read`), so every caller with access may, an add-only key included.

Removing a user or a key removes their reactions, each logged as a removal (`IFileReactionRepository.DeleteOfReactorAsync`,
called by `UserService.RemoveUserAsync` and `ShelfKeyRemoval`), so a replica removes them too. A grant taken
away keeps the reactions given under it.

## Endpoints (`ReactionsController`, under `api/shelves/{shelf}`)

| Endpoint | What it does |
|---|---|
| `PUT files/reactions` | Gives or takes back the caller's own reactions, as a batch ([Storage](../Storage/Storage.md)): `reactions`, each a `path`, a `reaction` and `given`, or `paths` with one `reaction` and `given`. Each item answers the file as it is then, with its reactions, or why it was refused (404 for a path that is no live file). Giving one already given and taking back one never given change nothing. |
| `GET files/reactions?path=` (or `id=`) | Every reaction to the file (`GivenReaction`): its kind, whether a user or a key gave it, the reactor's name, whether the caller did, and when; by kind, then oldest first. A key's name is shown to admins only, as keys are an admin's to see. |

A file's record and every listing of files (`entries`, `tree`, `search`, a deletion's tree) carry `reactions`:
each kind given, in the enum's order, with how many gave it and whether the caller did (`ListedFiles`); absent
for a file with none. Search takes `reaction` (files anyone gave that kind) and `myReaction` (files the caller
did) (`SearchCriteria`).

## A file's own rows

A reaction is a row its file owns (`ChangeEntityType.FileReaction`, in `ChangeEntityType.Owned`), with an id
derived from the file, the reactor and the kind (`FileReactionRecord.IdFor`, `StableEntityId`), so giving it
again is the same row. It goes with the file as plugins' documents do (`IFileOwnedRows`, kept by `FileOwnedTables`):

- it stays while the file is in the trash, and is there again once the file is restored;
- it goes with the file when the file is purged, by the foreign key and unlogged ([Change log](../ChangeLog/ChangeLog.md));
- a file stored over another keeps the other's reactions, and a move or a swap of the contents keeps them;
- a replica follows it as any entry, and passes over one whose file it does not hold ([Replication](../Replication/Replication.md)).

Reacting moves no `updatedAt`: a reaction says something about the file, and is no change to it. Giving or
taking one back makes its file's shelf's contents stale ([Invalidation](../Invalidation/Invalidation.md)), as
listings carry the counts: one taken back is a removal, whose file is found from the state the log held of it
before, or every shelf's contents once the log no longer holds that.

Reactions are not among what `ChangeEntityType.ForgetsEarlierStates` forgets: they say nothing of the contents,
and compaction keeps no more than the newest entry of each anyway.
