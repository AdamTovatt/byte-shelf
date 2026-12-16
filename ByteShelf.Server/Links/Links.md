# Links

What every kind of link that works without signing in shares: its row, its code, the access it works with,
and the shelf's list of them. The kinds are share links ([Shares](../Shares/Shares.md)), which share a file
or a folder, and upload links ([Storage](../Storage/Storage.md#upload-links-uploadlinks)), which store one
file at a path.

## Codes (`LinkCodes`)

A link is its kind's route, a slash and a code: 12 base62 characters from a CSPRNG, about 71 bits. The row
keeps only the code's SHA-256 (`code_hash`), so reading the database never hands out a working link; the
code is answered once, to whoever made the link. Codes of every kind are alike, so a kind answers only a code
whose row is of its kind: a share link's code at an upload link's route answers 404, as an unknown code does.

## Kinds (`LinkStore<TTarget>`, `ILinkKind`)

Each kind is a `LinkStore` of its own target (`ShareLinks`: `ShareLinkTarget`; `UploadLinks`:
`UploadLinkTarget`), registered with `AddLinkKind`. The store makes and finds its links; the kind says how its
target fills the row's columns, what its maker must still be allowed at each use, and how it is listed. The
columns are the table's, so `LinkColumns` and the repository's queries name every kind's; which a kind fills is
its own to say, and the table's CHECK holds each kind to its own. The list of links (`LinkService`) knows each
kind by the `kind` its rows hold.

## Access (`LinkStore.ResolveAsync`)

A link works with its maker's access, as it is now, checked on every use: the key, user or connection is
looked up
(`ShelfCallers`) and asked `IShelfAccessResolver` as for any request; an ended connection is no maker at
all. While the maker has no access to the shelf the link answers 404, telling its holder no more than that it is not valid, and it works again if that
access comes back before it runs out. Then the kind checks what else its maker must still be allowed: to read
the shelf, for a share link; for an upload link, to store at its place, which must still take a plain file.

## Rows (`shelf_link`, `LinkService`)

Every link is a `shelf_link` row: its kind, its code's hash, what it reaches (a share link's file or folder
and how it opens, an upload link's place), who made it (a key, a user or a connection, exactly one), and
when it was made and runs out.
Revoking a link deletes its row, so no request made with it from then on is served; one already being served,
such as an upload whose body is still arriving, finishes. A link's row also goes with its shelf, its file or
folder (once purged) and the key, user or connection that made it: those references cascade, as nothing logs
a link's removal. An ended connection keeps its row, so ending one deletes its links with it
([Connections](../Connections/Connections.md)). Storage maintenance deletes the rows that have run out ([Storage](../Storage/Storage.md)); until
then a row past its expiry is never answered. Making a link needs what its kind's endpoint asks: `Read` for a
share link ([Shares](../Shares/Shares.md)), `Add` for an upload link, or `Write` for one that overwrites
([Storage](../Storage/Storage.md)). Nothing caps how many a caller makes.

Each server keeps its own links: the rows are not in the change log, so replication never carries them, as
each server makes its own codes. A replica makes share links of its own, lists them and revokes them
(`DELETE links/{id}` is allowed there); the primary never sees them, nor a replica the primary's.

Under `/api/shelves/{shelf}`, with `Read` (`LinksController`):

| Method and route | What it does |
|---|---|
| `GET links` | The links not run out, newest first (`ShelfLink`), each told apart by `kind`: a `share` link with whether it shares a file or a folder (`entry`), its id (`entryId`), how it opens (`opens`) and its path as it is now (null while that is in the trash); an `upload` link with the place it stores at (`path`), whether it overwrites and its description. Each with who made it (`createdBy`: kind, id, name, and whether it is the caller) and when it was made and runs out. Never a link's URL. |
| `DELETE links/{id}` | Revokes a link; 204, or 404 when there is no such link the caller may see. |

A caller sees and revokes the links it made; one with `Write` on the shelf, every link on it
(`LinkService.VisibleMaker`, the one place the rule lives). No use is counted: a link meant to be read once
is made with a lifetime of minutes and revoked after, since range requests make one use ill-defined.
