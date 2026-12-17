# Reactions

A reaction marks a file with one of six kinds (`FileReaction`): `love` ❤️, `good` 👍, `bad` 👎, `funny` 😂,
`toLookAt` 👀 (to look at later) and `done` ✅ (dealt with). It is never text. Each reactor gives each kind to a
file at most once, so a reaction is the file, the reactor and the kind.

## Who reacts

A reactor is a user or a shelf key (`ReactorKind`): the caller's `ShelfCaller.Reactor`, a `ReactorReference`,
which no connection can be, stored as the typed columns `user_id` and `shelf_key_id` (`CallerColumns`), exactly
one of them set, each a foreign key that cascades. A connection reacts as its user, so what it gives and sees as
its own are its user's. Reading the
shelf is enough to react (`ShelfOperation.Read`), so every caller with access may, an add-only key included.
A replica refuses every change, reactions included ([Replication](../Replication/Replication.md)).

Removing a user or a key removes their reactions, each logged as a removal (`file_reaction` is one of the
`CallerOwnedTables`, [Change log](../ChangeLog/ChangeLog.md)), so a replica removes them too. A grant taken
away keeps the reactions given under it.

## Endpoints (`ReactionsController`, under `api/shelves/{shelf}`)

| Endpoint | What it does |
|---|---|
| `PUT files/reactions` | Gives or takes back the caller's own reactions, as a batch ([Storage](../Storage/Storage.md)): `reactions`, each a `path`, a `reaction` and `given`, or `paths` with one `reaction` and `given`. The answer is 200 with one result per item: the file as it is then, with its reactions, or `error` with its code and reason (`not_found` for a path that is no live file). Giving one already given and taking back one never given change nothing. |
| `GET files/reactions?path=` (or `id=`) | Every reaction to the file (`GivenReaction`): its kind, whether a user or a key gave it, the reactor's name, whether the caller did, and when; by kind, then oldest first. A key's name is shown to admins only, as keys are an admin's to see. |

A file's own record and the listings that carry plugin fields (`entries`, `tree`, `search`, a deletion's tree)
carry `reactions`: each kind given, in the enum's order, with how many gave it and whether the caller did
(`ListedFiles`); absent for a file with none, and from every other answer naming a file (an upload, a swap, a
move, a group of duplicates, a description's result). Search takes `reaction` (files anyone gave that kind) and `myReaction` (files the caller
did) (`SearchCriteria`).

The kinds are fixed by the server and its schema, which ship together: `file_reaction`'s CHECK lists them, so
another kind is a release of the server with a migration. A client reads the reactions it is answered with
through `KnownReactionsConverter`.

## A file's own rows

A reaction is a row its file owns (`ChangeEntityType.FileReaction`, in `ChangeEntityType.Owned`), with an id
derived from the file, the reactor and the kind (`FileReactionRecord.IdFor`, `StableEntityId`), so giving it
again is the same row. It goes with the file as plugins' documents do (`IFileOwnedRows`, kept by `FileOwnedTables`,
whose `Create` is the one list of those tables, for the server and a backup alike):

- it stays while the file is in the trash, and is there again once the file is restored;
- it goes with the file when the file is purged, by the foreign key and unlogged ([Change log](../ChangeLog/ChangeLog.md));
- a file stored over another keeps the other's reactions, and a move or a swap of the contents keeps them;
- a replica follows it as any entry, and passes over one whose file it does not hold ([Replication](../Replication/Replication.md)).

Reacting moves no `updatedAt`: a reaction says something about the file, and is no change to it. Giving or
taking one back makes its file's shelf's contents stale ([Invalidation](../Invalidation/Invalidation.md)), as
listings carry the counts: each entry of one names its file as its owner, one taken back too.

Reactions are not among what `ChangeEntityType.ForgetsEarlierStates` forgets: they say nothing of the contents,
and compaction keeps no more than the newest entry of each anyway.
