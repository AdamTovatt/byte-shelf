# Shares

What a share link answers, without a token, and what its share page reads. Making, listing and revoking
links, and how a link names its row, are in [Storage](../Storage/Storage.md#share-links-sharelinks).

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
again (`SharedEntries.OpenPageAsync`): its maker's access as it is then (`LinkAccess`), and what it shares as it
is then, so a revoked link, one run out, one whose maker lost access or whose file or folder is in the trash
answers 404 from that read on, and one whose file or folder was encrypted since answers 409.

| Method and route | What it does |
|---|---|
| `GET` | What the link shares (`Share`): `entry` (`file` or `folder`), its `name` ("Shared folder" for a shelf's root), `expiresAt`, and for a file its record (`SharedFile`). |
| `GET entries?path=` | A folder link's folder at `path` below the shared folder, the shared folder itself without one (`SharedFolderListing`): its `folders`, each with how many folders and files it holds directly that the link reaches (`itemCount`), and its `files`, each by name. 400 for a path that is not one, 404 for a file link and a path the link does not reach. |
| `GET content?path=&id=&download=` (and `HEAD`) | A file the link reaches, by `path` below the shared folder or by `id`, as `GET content` serves it; for a file link neither is needed, and one given must name its file. 400 for a path that is not one, 404 for a file the link does not reach. |
| `GET derived?path=&id=&kind=` (and `HEAD`) | What a plugin made of such a file, as `GET files/derived` serves it (`IDerivedFileService`, [Derived files](../Derived/Derived.md)): one missing is made as it is asked for (10 seconds, then 503) and counts in the shelf's quota, but a `stream`, which is never made when asked for. |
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

Nothing a page reads names the shelf, its id, or a path from its root: paths are below what the link shares
(`/` and its name, for a file link), and the shared folder's own name is shown but for a shelf's root, which
is named "Shared folder", never by the shelf's name. Refusals name what the link shares as "What this link
shares", never by its path.
