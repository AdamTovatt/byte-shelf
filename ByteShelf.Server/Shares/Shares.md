# Shares

Share links: making one, what it answers without a token, and what its share page reads. Listing and
revoking links, their codes, and the maker's access every use checks are every kind's, in [Links](../Links/Links.md).

## Making a link (`ShelfSharesController`, `ShareLinks`)

A link shares a file or a folder with someone who has no access, for the caller's pick of lifetime: a
day by default, at most 7 days (`ShareLink.Lifetime.Normalize`). It is `/s/{code}`. The row names the file or
folder by id and how the link opens (`ShareLinkTarget`: `FileShareTarget`, `FolderShareTarget`): a file's as
its contents (`file`, the API's default, for programs and agents) or as a share page (`page`), a folder's
always as a page. `ShareLinks` stores links; what a link may share as it is made and at each use is
`SharedEntries`' (below).

Under `/api/shelves/{shelf}`, with `Read`:

| Method and route | What it does |
|---|---|
| `POST share-link?path=&opens=&expiresInMinutes=` | A link that shares the file or folder `path` (or `id`) names without a token for `expiresInMinutes` (1 to 10080, 1440 by default), with its `id` to revoke it by. A file's link opens as `opens`: `file`, its contents (the default), or `page`, a share page; a folder's always as a page. Making one is a read (and on a replica, a link of the replica's own); 400 for a lifetime outside those bounds or a folder asked to open as `file`, 409 for an encrypted file or a folder that is or is inside an encrypted one. |

An unknown, expired or revoked code answers 404, as does a link whose file or folder is in the trash; a
restored one keeps its id, so its unexpired links work again. A file stored over the shared one is a new
file, so the link no longer reaches it; one encrypted or decrypted in place keeps its id, so the link
serves its contents as they are then, and answers 409 while it is encrypted. A folder link reaches what
is under the folder at each use, and nothing encrypted. Serving a link is recorded nowhere. A link reads
with its maker's access ([Links](../Links/Links.md#access-linkstoreresolveasync)), and its maker must still be
allowed to read the shelf. `ShareLinks` makes the link with `PublicAddress.LinkTo`: absolute on `APP_BASE_URL` when that is set, which
clients keep as it is; otherwise (Development only) a path from the server's root, which each client makes
absolute against the address it reaches the server by.

## `/s/{code}` (`ShareLinkController`)

`GET` or `HEAD`:

- A link that opens as the file serves its contents as `GET content` does (`FileContentResponse`):
  `Range`, `If-None-Match`, `If-Range`, `download=true` and the same headers. 404 once it has run out or
  been revoked, while its file is in the trash, or while its maker may not read the shelf; 409 while the
  file is encrypted.
- A link that opens as a page answers the web UI's entry document (`StaticFileCachePolicy.TrySendPageAsync`),
  uncached as the app's own routes are. The document holds nothing of the link's: the page learns what the link
  shares, and whether it still works, from the reads below. A server with no web UI to send answers 404 saying so.
- A code that names no link (or one that ran out or was revoked) is a 404: with the web UI's document to a
  browser's navigation (`Accept: text/html`), whose page then tells its holder the link no longer works, and
  an `ErrorResponse` to anything else.

## The page's reads (`SharesController`, `/api/shares/{code}`)

Only for a link that opens as a page; for one that opens as the file each is a 404. Every read opens the link
again (`SharedEntries.OpenPageAsync`): its maker's access as it is then, and what it shares as it
is then, so a revoked link, one run out, one whose maker lost access or whose file or folder is in the trash
answers 404 from that read on, and one whose file or folder was encrypted since answers 409.

| Method and route | What it does |
|---|---|
| `GET` | What the link shares (`Share`): `entry` (`file` or `folder`), its `name` ("Shared folder" for a shelf's root), `expiresAt`, and for a file its record (`SharedFile`). |
| `GET entries?path=` | A folder link's folder at `path` below the shared folder, the shared folder itself without one (`SharedFolderListing`): its `folders`, each with how many folders and files it holds directly that the link reaches (`itemCount`), and its `files`, each by name. 400 for a path that is not one, 404 for a file link and a path the link does not reach. |
| `GET content?path=&id=&download=` (and `HEAD`) | A file the link reaches, by `path` below the shared folder or by `id`, as `GET content` serves it; for a file link neither is needed, and one given must name its file. 400 for a path that is not one, for both `path` and `id`, and for neither through a folder link; 404 for a file the link does not reach. |
| `GET derived?path=&id=&kind=` (and `HEAD`) | What a plugin made of such a file, as `GET files/derived` serves it (`IDerivedFileService`, [Derived files](../Derived/Derived.md)): one missing is made as it is asked for (10 seconds, then 503) and counts in the shelf's quota, but a `stream`, which is never made when asked for. `kind` is needed. 400 and 404 as for `content`, and the rest of `GET files/derived`'s answers: 404 when nothing makes it, 503 while it is being made. |
| `GET documents?path=&id=` | What plugins found in such a file's contents, for the page's viewers (`SharedFileDocuments`): each installed plugin's document about the contents, by its id (`contents`), made from contents the holder may read anyway. Nothing the server read of them, as when or where a photo was taken or the camera, and none of what plugins keep about the file itself for the shelf's people. 400 and 404 as for `content`. |
| `GET plugins` | The plugins' parts in the web UI (`PluginModules`): each one's id and the addresses of its module and stylesheet, served without sign-in at addresses that name no version ([Plugins](../Plugins/Plugins.md)). `GET /api/plugins` stays for those signed in, as it names each plugin's version. |

## What a link reaches (`SharedEntries`)

The one place the rule lives, as a link is made (`CreateLinkAsync`, which `ShareLinks` then stores) and at
each use. A file link reaches its file, by id, while it is live and plain. A folder link
reaches its folder, by id, while it is live and neither encrypted nor inside an encrypted folder, and what is
under it as it is at each use: a file added later is reached, one moved out is not. An encrypted file under it,
and an encrypted folder with everything under that, are left out of every listing and not reached when asked
for, which answers 404 as anything else outside the link does.

Whatever names a file, a path or an id, it is reached by walking down from the shared folder by name through
live folders that are not encrypted (`WalkAsync`); an id is first turned into its path below the shared folder,
and the file found at that path must be the one the id names. So nothing outside the folder, on another shelf,
in the trash or encrypted is reached by an id, and a path is checked by `ShelfPath`'s rules (no `.` or `..`)
before it is walked.

What is reached is a `SharedEntries.ReachedFile`, which only that walk makes (its constructor is private),
and every read of a file through a link takes one: its contents, its derived files and its documents. So a
read the rule has not passed cannot be written, and a new one must take a `ReachedFile` too, rather than hand
the shelf of the link's access to a service.

Nothing a page reads names the shelf, its id, or a path from its root: paths are below what the link shares
(`/` and its name, for a file link), and the shared folder's own name is shown but for a shelf's root, which
is named "Shared folder", never by the shelf's name. Refusals name what the link shares as "What this link
shares", never by its path.
