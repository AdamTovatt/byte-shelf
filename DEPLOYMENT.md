# Deploying ByteShelf

ByteShelf is installed and updated with updaemon 1.0 or later from this repository's GitHub releases.
`dotnet publish ByteShelf.Server` produces the executable with its `updaemon.json`, which tells
updaemon how to run it and which settings it reads, and the web UI's build in `wwwroot/`. Publishing
builds the web UI, so it needs Node.js and npm. The running server needs one writable folder, the
root, and nothing else on disk. It makes no pictures itself: thumbnails, previews and those `/mcp`
shows agents come from plugins that make them ([Plugins](ByteShelf.Server/Plugins/Plugins.md)), and
without one there are none.

The server finds `wwwroot/` and `appsettings.json` beside its executable, whichever folder it is
started from; `--contentRoot` and `ASPNETCORE_CONTENTROOT` are ignored.

## Releases

Each release is made by pushing a tag. A tag's version must equal `<Version>` in its project's csproj,
or nothing is released, and each package's `<PackageReleaseNotes>` is its release notes on nuget.org.

- `server-v<version>`, such as `server-v2.0.0`, runs `.github/workflows/release-server.yml`. The release
  holds `byteshelf-linux-arm64.zip` and `byteshelf-linux-x64.zip`, each a self-contained publish with
  `updaemon.json` at its root, `byteshelf-<id>.zip` for each plugin in `plugins/`, the source of the
  ffmpeg the video plugin carries (`ffmpeg-<build>-source.tar.xz`), and a `SHA256SUMS` that updaemon
  checks each download against. Its notes are `<PackageReleaseNotes>` in `ByteShelf.Server.csproj`,
  above the pull requests GitHub lists since the previous `server-v` tag.
- `client-v<version>` publishes ByteShelfCommon and ByteShelfClient to NuGet and makes no GitHub release.
- `cli-v<version>` publishes the [CLI](ByteShelf.Cli/README.md) to NuGet, and through
  `.github/workflows/release-cli.yml` as a release of its own: one self-contained
  `byteshelf-cli-<rid>.zip` for each of `linux-x64`, `linux-arm64` and `osx-arm64` with `updaemon.json`
  at its root, and a `SHA256SUMS`, made only once the CLI's tests pass and each binary has run on its
  own platform. Its notes are `<PackageReleaseNotes>` in `ByteShelf.Cli.csproj`, above the pull requests
  GitHub lists since the previous `cli-v` tag.
- `ffmpeg-<build>` publishes the video plugin's ffmpeg as a release of its own
  (`.github/workflows/ffmpeg.yml`, [video](plugins/video/README.md)).

Only the server's release is ever marked latest, so the latest release is always the server's: the one
`updaemon install byteshelf --from github:AdamTovatt/byte-shelf` installs and updates to. The CLI's
source, `github:AdamTovatt/byte-shelf@cli-v`, takes the newest `cli-v` release instead.

## Installing

1. Install it with updaemon, giving the two required settings (table below):

   ```bash
   updaemon install byteshelf --from github:AdamTovatt/byte-shelf \
     --set BYTESHELF_ROOT=<root> --set APP_BASE_URL=https://shelf.example.com
   ```

   `BYTESHELF_ROOT` is a folder that the user the service runs as owns or can create: root for a
   system-wide install, unless `--run-as <user>` is given. updaemon asks for any required
   setting not given, and `updaemon set byteshelf KEY=VALUE` sets the others later, such as
   `POSTMARK_API_KEY`, which it keeps as a secret. Without updaemon, publish with
   `dotnet publish ByteShelf.Server -c Release -o <folder>` and run the `ByteShelf.Server`
   executable in it under any service manager, with the same variables in its environment.
2. Choose where it listens with `ASPNETCORE_URLS`, such as `http://127.0.0.1:5000` behind a reverse
   proxy (`--set ASPNETCORE_URLS=...`). Unset, Kestrel listens on `http://localhost:5000`.
3. updaemon starts it as a service, and restarts it after each `updaemon set`. The first start
   creates the root (unless step 4 ran first), migrates its database and generates its secrets, and
   logs that there are no users yet.
4. Create the first admin on the server's machine, as the user the service runs as, while it runs or
   before its first start, which this then does in its place for the root and its database:
   `byteshelf-server --create-user <email> --name "<name>" --admin`, which asks for the password (see
   [Users from the command line](#users-from-the-command-line)). Then sign in at `APP_BASE_URL`.
   `byteshelf-server` is the command updaemon puts on PATH: it runs `ByteShelf.Server` with the
   app's settings, `BYTESHELF_ROOT` among them; without updaemon, run
   `BYTESHELF_ROOT=<root> ByteShelf.Server` with the same arguments. Whoever runs it owns a root it
   creates, and the server opens only a root its own user owns, so never run it as another user
   before the first start.

Setting `INITIAL_ADMIN_EMAIL` and `INITIAL_ADMIN_PASSWORD` before the first start creates that admin
instead of step 4; remove them once it exists.

Every start migrates the database first. `ByteShelf.Server --migrate-only` (with `BYTESHELF_ROOT`)
only migrates it and exits, for running migrations as their own step before a start. The log has a
line for each migration applied, in order ("Applied the migration v0001_create_auth_tables."), or
"Database is up to date." when none was needed. A migration that fails stops the start (or
`--migrate-only`, with a nonzero exit) with an error naming it; those applied before it stay
applied, and the next run carries on from the one that failed. Every run, one with no migration to
apply included, also remakes the database's triggers and recounts every shelf's used bytes, a pass
over every file row.

## Users from the command line

For when no admin can sign in, the server's executable changes users of its root directly, with the
server running or stopped. Run it on the server's machine, as the user the server runs as, with
`BYTESHELF_ROOT` set to the root:

```
ByteShelf.Server --create-user <email> --name "<display name>" [--admin]
ByteShelf.Server --reset-password <email>
ByteShelf.Server --set-admin <email>
ByteShelf.Server --unset-admin <email>
```

A new password is never an argument, which other users of the machine could read: it is typed twice
at the terminal without being shown, or read as one line from stdin when stdin is redirected
(`< password-file`). The commands go through the same rules as the API: password length, a taken
email, never removing the last admin. A reset ends every session and reset link of that user: the
access tokens they hold are refused at once, and none of their sessions can be renewed. The change
log records each change, so replicas follow. A replica refuses them; run them on its primary.

They never migrate an existing database, which the running server may be using: a database an older
version left is refused until this version has started on it or `--migrate-only` has run. A root with
no database yet is refused too, except by `--create-user`, which creates it and its database first,
as the first start would, so the first admin can exist before the server first starts; it removes them
again if the user is not created. The others refuse such a root rather than create one at a mistyped
path. Exit codes: 0 done, 1 refused or failed (the reason is logged), 2 the arguments are wrong or
`BYTESHELF_ROOT` is not set.

## Forgetting a plugin

A plugin that is uninstalled keeps what it kept about files, for it to come back to. To delete it for good:

```
ByteShelf.Server --forget-plugin <plugin id>
```

It runs as the user commands do, with the server running or stopped, and answers the same exit codes. It
deletes what the plugin read from contents and its documents about files, and replicas follow; a replica
refuses it. Uninstall the plugin and restart the server first: a server running with the plugin reads the
contents again ([Metadata](ByteShelf.Server/Metadata/Metadata.md)).

## Environment variables

| Variable | Required | Meaning |
|---|---|---|
| `BYTESHELF_ROOT` | yes | The root folder. Created on first start, or by `--create-user` or `--follow` run before it, with `objects/`, `staging/` and `keys/` inside (and `derived/`, which may be emptied while the server is stopped), owned by whoever created it. The server makes it reachable by its owner only on every start, so it must be owned by the user the server runs as. |
| `APP_BASE_URL` | outside Development | The public URL, e.g. `https://shelf.example.com`. Password-reset links, the share links the API answers (the web UI's Share dialog, the CLI's and MCP's `share`) and upload links point at it. Passkeys are made for its host, and are off without it or when it is plain http to anything but this machine; so is connecting MCP clients through OAuth, whose issuer it is ([MCP](#mcp)). |
| `POSTMARK_API_KEY` | to send email | A Postmark server token. Without it no email is sent (see [Email](#email)). |
| `EMAIL_FROM_ADDRESS` | with `POSTMARK_API_KEY` | The address mail is from, a sender confirmed in Postmark. The server refuses to start with a token and no address. |
| `EMAIL_FROM_NAME` | no | The name mail is from. `ByteShelf` by default. |
| `REMOTE_CLAUDE_DEV_MAIL_DIR` | no | A folder each email is written into as a file instead of being sent, in any environment, unless `POSTMARK_API_KEY` is set. Set by remote-claude for a dev server; see [Email](#email). |
| `INITIAL_ADMIN_EMAIL`, `INITIAL_ADMIN_PASSWORD` | no | Create the first admin while there are no users; ignored afterwards and can be removed. Without them, create it with `--create-user`. Ignored on a replica, whose users come from its primary. |
| `INITIAL_ADMIN_DISPLAY_NAME` | no | The first admin's display name; the email's local part otherwise. |
| `BYTESHELF_RESTORE_WINDOW_DAYS` | no | How long a deletion can be restored before it is purged. Whole days, 30 by default, at most 3650. |
| `BYTESHELF_REPLICATION_ALERT_MINUTES` | no | How long replication may go wrong before the admins are emailed (see [Replicas](#replicas)). Whole minutes, 60 by default; at least 10, twice the longest a replica waits between failed attempts, and at most 43200 (30 days). |
| `BYTESHELF_PLUGINS` | no | The folder whose folders are plugins (see [Plugins](#plugins)). Unset, none are loaded. updaemon 1.1 or later sets it, and refuses it as a setting. |
| `BYTESHELF_TRUSTED_PROXIES` | behind a proxy | Comma-separated IPs or CIDR ranges of the reverse proxies in front of the server. Their `X-Forwarded-For` and `X-Forwarded-Proto` are believed, so rate limits and the sign-in delay count each client rather than the proxy. Loopback is always trusted. |
| `ASPNETCORE_URLS` | no | Where Kestrel listens. |

A secret is generated into `keys/` on first start, readable by the owner only: `jwt-secret` signs
sign-ins. It travels with the root, so a copied or restored root keeps its sign-ins. A root made by an
earlier version may also hold `keys/link-secret`, which signed links before they carried codes: nothing
reads it, and it can be deleted.

Links that work without signing in, the share links any key or user with read access can make for up to
7 days and the upload links any key or user that may store can make for up to 24 hours, need no secret:
each carries a random code, of which the database keeps only the hash. A copied or restored root keeps its
unexpired links. A single link is revoked in the web UI's shelf settings (Links), with
`byteshelf link revoke`, or with the API. An upgrade that changes the form of links ends every link made
before it, and its release notes say so.

## Email

The server sends its email, such as password-reset links, through Postmark when `POSTMARK_API_KEY`
and `EMAIL_FROM_ADDRESS` are set. Open and link tracking are always off, whatever the Postmark
server's settings, so a link arrives as written. A send Postmark refuses is logged as an error.

Without a token no email is sent, and the server says so at startup. When `REMOTE_CLAUDE_DEV_MAIL_DIR`
is set, which remote-claude does for a dev server it starts, each email is written there as a file
for remote-claude to show ([Email](ByteShelf.Server/Email/Email.md)), in any environment. Without
either, a user who asks for a password reset gets the same 204, but no link reaches them: outside
Development the server logs only that a reset email was asked for, never the link. So a forgotten
password cannot be reset by email; on the server's machine `--reset-password` sets a new one
([Users from the command line](#users-from-the-command-line)). In Development the link is written to
the log instead. Reset links
wait in an outbox in memory that holds 100: when it is full a new link is dropped with a warning,
links still waiting are lost on a restart, and a failed send is not retried
([Users](ByteShelf.Server/Users/Users.md#password-reset)). Replication alerts ([Replicas](#replicas))
then reach only the server's log.

## Logging

The server logs to the console. `appsettings.json` beside the executable sets the levels: Information
for the server's own messages, Warning for ASP.NET Core's (`Microsoft.AspNetCore`). Keep ASP.NET
Core at Warning or above: at Information it logs every request's URL, and share, upload and reset
links carry their secret code or token in the URL.

## Rate limits

Every request counts against limits per caller and per minute. The caller is the signed-in user, or
the shelf key, or the connection (an MCP client signed in through OAuth), or else the client's address, which behind a proxy needs `BYTESHELF_TRUSTED_PROXIES`.

| Tier | Requests per minute | Applies to |
|---|---|---|
| Global | 1,200 | every request, beside any tier below |
| Strict | 60 | signing in, with a password or a passkey, and renewing a session together (`/api/auth/login`, `/api/auth/passkey/ceremony`, `/api/auth/passkey`, `/api/auth/refresh`); changing your own password; an MCP client registering and asking to connect (`/oauth/register`, `/oauth/authorize`) |
| Very strict | 10 | asking for a password reset and completing one; a replica accepting a pairing code |

A request past a limit gets 429 with an error message, and the window starts over each minute.
Separately, failed sign-ins from one address are slowed down step by step until one succeeds, and
one user may hold 10 live-update streams at once. A replica's feed calls, which carry its
credential, are outside the limits.

## Behind a reverse proxy

- Set `BYTESHELF_TRUSTED_PROXIES` to the proxy's address.
- Allow large request bodies (single uploads have no size limit of their own; chunks of a resumable
  upload are at most 64 MiB). For nginx: `client_max_body_size 0;`.
- Do not buffer requests or responses, so uploads stream to disk and the live-update stream stays
  open. For nginx: `proxy_request_buffering off; proxy_buffering off;`. The live-update stream also
  sends `X-Accel-Buffering: no`.
- Pass `Authorization` through for `/mcp` and `/api` (nginx does by default): MCP clients send their
  shelf key or their connection's token there.
- Pass what is under `/.well-known/oauth-` and `/oauth/` to the server: an MCP client finds where to
  sign in, and signs in, there.
- Serve over HTTPS, at the server's own paths (no path prefix the proxy strips): the web UI opens,
  previews and saves files under `/api/open` with the session's token in a `Secure` cookie scoped to
  that path, which a browser keeps only over HTTPS. Over plain HTTP it falls back to reading each
  file whole into the page, which works but holds large files in memory. Do not log request or
  response headers at the proxy: that cookie carries the token, as `Authorization` does. Nor request
  URLs, which a proxy's access log holds by default: share, upload and reset links carry their secret
  code or token in the URL, so a log of them is a list of working links.
- Leave framing and loading to the page itself: a proxy that adds `X-Frame-Options: DENY` or
  `frame-ancestors 'none'` to what is under `/api/open` (`SAMEORIGIN` and `'self'` work), or a
  `Content-Security-Policy` that does not allow frames and media from `'self'` and `blob:`, and images
  from those and `data:`, breaks the web UI's previews. One that does not allow inline scripts
  (`script-src 'self' 'unsafe-inline'`) stops every plugin's part in the web UI: the import map they need
  is one, and changes with every release, so a hash of it does not last.
- Passkeys need the browser to reach the server at `APP_BASE_URL`'s host, over HTTPS (or plain HTTP
  to localhost): a passkey is made for that host and works on no other.
- Allow long request lines: a path of up to 4096 characters travels in the query string,
  percent-encoded, and the server accepts lines of about 98 KB. For nginx:
  `large_client_header_buffers 4 128k;` (its default of 8k answers 414 for a long path).

## MCP

`/mcp` serves agents with a shelf key, and MCP clients a user connects through OAuth. Connecting
needs `APP_BASE_URL` to be an address an OAuth issuer may have: HTTPS, or plain HTTP to this machine.
With any other the server starts with connecting off and says so in its log, and keys work as
before. Each server, a replica too, connects clients itself: a connection made on one is unknown to
another. Its tools call the server's own API at
the first plain-HTTP address Kestrel is bound to (from `ASPNETCORE_URLS`, `--urls` or Kestrel's own
settings), as bound: a server bound to a single interface's address calls itself there, and one on
all interfaces, such as `http://+:5000`, at `127.0.0.1`. So the server must listen on plain HTTP
somewhere; one on HTTPS or a Unix socket alone cannot run them. Those calls count against the key's
rate limit beside the MCP request itself.

## Plugins

updaemon 1.1 or later installs a plugin as one of the server's and keeps it updated with it: `updaemon install byteshelf/<id>` for one released with the server, and with `--from`, such as
`--from github:<owner>/<repository>/<asset>`, for another. It sets `BYTESHELF_PLUGINS` itself, so a
plugin built by hand ([from a checkout](plugins/README.md)) is for a server without updaemon: set the
variable and put plugins into folders under the one it names.

A plugin is a folder that adds to the web UI, the server, or both
([Plugins](ByteShelf.Server/Plugins/Plugins.md)). The server loads every folder directly under the
one `BYTESHELF_PLUGINS` names when it starts; adding or removing one takes a restart. Never change a
plugin's files under a running server: browsers keep them for good at an address made when it started.
Stop it first, or put a new folder in the old one's place and restart. Keep the folder of plugins
outside the root, so backups hold no code. Plugins are neither backed up nor copied to replicas: each
server has those installed on it. What they keep about files is both: it is in the database.

**A plugin runs with full trust, and there is no sandbox.** In the web UI it can do what the
signed-in user can and reads what the page holds, the session and unlocked passwords included; on the
server it can do what the server can. Install only what you trust that far, at your own risk. On a machine others
use, run the server with systemd's `PrivateTmp=yes`: the images plugin's ImageMagick reads settings from `/tmp`.
The video plugin brings its own ffmpeg, for Linux x64 and arm64, so its zip is some 45 MB; it serves the contents
it reads to ffmpeg on the loopback, on a port of the moment and at an address no one can guess, which a firewall
that blocks the loopback stops ([video](plugins/video/README.md)).

A plugin the server cannot load is skipped and logged, and admins see it with the reason on the
Settings page; the server starts without it. `ByteShelf.Server --check-plugin <folder>` says
beforehand whether this server would load the plugin in a folder: exit code 0 if it would, 1 if not,
with the reason, 2 for wrong arguments. It starts nothing, needs no root and goes by none of the
settings above. What it cannot tell is in
[Plugins](ByteShelf.Server/Plugins/Plugins.md#loading-byteshelfpluginhost): above all, whether
the plugin works once running. One whose background work fails goes on without it, and the Settings page says
why; other failures of a plugin's can still stop the server, as it starts or later. One whose reader of files'
contents cannot run reads nothing until it can, which every pass tries anew, and the Settings page says
why, as it does of what keeps its maker of thumbnails and the like from running. Contents either fails on are in
the server's log alone.

## Replicas

A replica is a second server, installed the same way with a root of its own, that keeps a whole copy
of the primary, but for its [plugins](#plugins), and follows it
([Replication](ByteShelf.Server/Replication/Replication.md)). It needs to reach the primary's
`APP_BASE_URL`, which must be the address the primary answers at (the replica follows no redirects);
nothing needs to reach the replica but its own admins and readers.

1. Start the replica on a new, empty root with its own first admin (step 4 of
   [Installing](#installing)), and create no shelves on it. Not
   a copy of the primary's root: that would be the same instance, and pairing would be refused.
2. On the primary, as an admin, on the Replication page, make a pairing code. It works once, for
   15 minutes.
3. On the replica, as its admin, on the Replication page, choose Follow a primary, paste the code
   and give the replica a name, which the primary lists it by. The replica copies the primary, its
   users included: from then on its admins sign in with their accounts on the primary.
   Passkeys come with them, but one signs in only at the host it was made for: on a replica under
   another hostname than the primary's, users sign in with their password.

The same page shows on the primary each replica and how far behind it is, and on a replica the
primary it follows and the last error (`GET /api/replication` answers the same). A replica only reads.
A file or directory purged on the primary stays in the replica's trash until the replica's own restore
window has passed since it was deleted. To get it back, download it from the replica's trash (a file
from the web UI's Trash page, a whole directory with `byteshelf get-deleted <shelf> <deletion-id>`)
and upload it to the primary; what plugins keep about it does not come along. The exception is a file's old contents when it is encrypted or
decrypted in place: they leave the replica as soon as it applies that change, as they left the primary.

Each server emails its admins when replication has gone wrong for longer than
`BYTESHELF_REPLICATION_ALERT_MINUTES` (60 by default), and again when it recovers. A replica's users
are its primary's, so the same admins hear from every server: when the primary goes down, one email
from each replica. The primary watches each replica: one that has asked it for nothing (changes, a
page of a copy, or a file) for that long, or one following its changes but still to apply one older
than that; a replica taking a whole copy is not counted behind. A replica watches its primary:
every attempt to follow it has failed for that long, which is also how a primary that is down
shows; a copy that takes long without failing is no problem. While a problem lasts it is emailed
again at most once a day, and a restart sends nothing twice. A server counts silence and failing only
from its own start, as nothing could reach it while it was down. A problem open when it stopped is
neither cleared nor repeated until the server hears how things stand, or the problem has lasted long
enough since the start to count again. The email says which server noticed,
which replica or primary it concerns, what is wrong and since when. Every alert is also logged as a
warning, so a server without a mail provider ([Email](#email)) still has it in its log.

Upgrade a replica together with its primary, primary first. A replica older than its primary stops at
the first change it does not know and says to update. One newer than its primary stops at the first
change in a shape it no longer takes, and says to run the same version on both. Either way it picks up
where it stopped once both run the same version, and nothing it applied is lost. `byteshelf version`,
signed in to a server, prints the release it runs, so running it against each shows whether they match.

To make a replica the primary, promote it on its Replication page, then point clients and
`APP_BASE_URL` at it. Stop the old primary: other replicas keep following it, and pairing them with the
new one needs servers without shelves, in practice new roots.

Every step above can be done without the web UI. An admin signed in with the `byteshelf` CLI runs
`byteshelf replication` (the status), `replication code`, `replication follow <code> --name <name>`,
`replication forget <replica>` and `replication promote`. On the server's own machine, with no
login, as the user the server runs as and with `BYTESHELF_ROOT` set, the server's executable does the
same to its root, with the server running or stopped:

```
ByteShelf.Server --replication-status
ByteShelf.Server --replication-code
ByteShelf.Server --follow <code> --name "<this server's name on the primary>"
ByteShelf.Server --forget <replica id or name>
ByteShelf.Server --promote
```

`--replication-code` also needs `APP_BASE_URL`, which the code names. These go through the same
rules as the API: a code works once for 15 minutes and not on a replica, and only a server without
shelves or replicas of its own can follow. A running server starts following within 2 seconds of
`--follow`; after `--promote` it applies nothing more from the old primary, even changes it had
already fetched. Like the user commands they never migrate an existing database. On a root with no
database yet, `--follow` creates the root and its database first, so a replica can be paired before
its first start (run it as the service user, as for `--create-user`), and removes them again if the
pairing fails; the others refuse such a root. Such a replica needs no first admin and ignores
`INITIAL_ADMIN_*`: at its first start it logs that it is waiting for the primary's copy, which brings
the primary's users, rather than that there are no users. Exit codes: 0 done, 1 refused or failed
(the reason is logged), 2 the arguments are wrong, or `BYTESHELF_ROOT` (or, for
`--replication-code`, `APP_BASE_URL`) is not set.

## Backups

While the server runs, with the same `BYTESHELF_ROOT` (the only variable it reads):

```bash
BYTESHELF_ROOT=/srv/byteshelf ./ByteShelf.Server --backup /backups/byteshelf-2026-03-01.zip
```

This writes a consistent zip ([Backup](ByteShelf.Server/Backup/Backup.md)): the database as of one
moment, the objects its files point at, and `keys/`; no [plugins](#plugins). Unzipped, it is a root a
server starts from. The zip is readable by its owner only, since it holds password hashes and the
server's secrets. It must be written outside the root, to a folder with room for both the zip and a copy of the database,
which is written beside it while the backup runs. Exit code 0 means it was written; 1 that it failed
and wrote nothing, such as for a damaged object or a root without a database; 2 that the zip's path
after `--backup` is not given or `BYTESHELF_ROOT` is not set.

A zip of a stopped server's root is a complete copy too. Restoring either onto a primary makes its
replicas take a whole copy once they notice, which [Backup](ByteShelf.Server/Backup/Backup.md) explains.

## Deleted data

What is deleted from the database, or replaced in it, is overwritten with zeros (SQLite's `secure_delete`), on
a primary and on its replicas: what was read from a file goes as the file is encrypted in place, and a file's
row once it is purged from the trash. The write goes to the write-ahead log, `byteshelf.db-wal`, and reaches
`byteshelf.db` at SQLite's next checkpoint, after some 1,000 pages of writes or when the database is closed, as
it is when the server is stopped normally; until then the old bytes are still in `byteshelf.db`.

The change log keeps what its entries said until they are compacted, up to about 30 days
([Background work](#background-work)): a deleted file's name and description, and a replaced password's hash.
What was read from contents it forgets at once. What tells of the plain contents of a file encrypted in place
it keeps for a day, so up to about 25 hours while the server runs: the contents' SHA-256 and size in the file's
earlier entries, and part of the SHA-256 in the entries of what was read from them. A replica counts the day
from when it applies the encryption. Another file that held the same plain contents, or still holds them,
keeps its entries for the 30 days.

This covers the database's rows and nothing else. It does not reach:

- **`byteshelf.db-wal`** itself: the old bytes may stay there until SQLite writes over them or the database is
  closed.
- **A row's earlier place**: when SQLite splits a full page it moves rows to another, and may leave a copy
  of one in the first page's unused space until that is written over. Deleting the row clears only where it
  is, so a few in ten thousand deleted rows leave such a copy.
- **What was deleted without it**, by an earlier version of the server or by another program: the bytes
  stay until SQLite writes over the space they were in.
- **Files outside the database**, which are removed and never overwritten, so the file system may keep their
  bytes: the contents under `objects/` of deleted files and the plain contents of a file encrypted in place,
  a backup's copy of the database (`<zip>.db.partial`), and what a file was shortened by. Backups made earlier
  keep what they have.

The second and third go when the database is rebuilt, which the server never does by itself, since it takes
as long as the database is large. With the server stopped, as the user it runs as, with SQLite's own
command-line tool:

```bash
SQLITE_TMPDIR="$BYTESHELF_ROOT" sqlite3 "$BYTESHELF_ROOT/byteshelf.db" 'VACUUM;'
```

It writes two more copies of the database while it runs, one of them in a temporary folder, which
`SQLITE_TMPDIR` puts inside the root, where no other user reaches it; the root's disk needs room for both.

## Moving to another machine

All an instance has is in its root, but for its settings and its plugins' code.

1. Stop the server, and keep it from starting again, as two would go their own ways. updaemon starts a
   stopped one again when it updates it; `updaemon remove byteshelf` ends that and leaves the root, but forgets
   the settings, so note them first.
2. Copy the whole root, modes kept, to a folder owned by the user the server will run as there: what is in
   `keys/` only its owner can read. `staging/` holds uploads in progress, which go on there. A server that
   stopped normally leaves no `byteshelf.db-wal`; one that was killed does, with changes that are not in
   `byteshelf.db` yet, so copy it too. `derived/` may be left out: what is in it is made again.
3. Install the server ([Installing](#installing)), in the same version or a newer one, with the settings
   noted and `BYTESHELF_ROOT` naming the copy. Copy first: updaemon starts what it installs, which makes a new
   root where there is none. Skip step 4 there: the users are in the root.
4. Install the plugins. What they kept about files is in the root. A server that starts without those that made
   what is in `derived/`, as it does with updaemon until they are installed, removes it.
5. Have the address in `APP_BASE_URL` lead to the new machine, and set anew what names the old one, such as
   `BYTESHELF_TRUSTED_PROXIES`.

At the same `APP_BASE_URL`, sessions, shelf keys, passkeys and links go on working, and replicas go on from where
they were. At another one, a link works only with the new address put into it, passkeys do not work, and
replicas cannot follow: each keeps the URL it was paired with, and pairing it again takes a new root. A replica
itself moves in the same way, to any address: its primary never calls it, and its pairing is in its root.

## Background work

The server cleans up after itself: hourly it removes abandoned uploads, staging leftovers, the trash
past its restore window, and objects no file points at, drops what was read from contents no longer
stored, and compacts the change log (entries older than 30 days that something newer replaced, removals
that old, and entries of what plugins kept about files purged since; and, a day after a file is encrypted
in place, its plain states and the entries of what was read from its plain contents); daily it deletes
expired sign-in and reset tokens. After every upload, and hourly, it reads what the contents of new files say, and has
plugins read them. A failed pass is logged as an error and the next one runs on schedule. A replica
also follows its primary continuously, every two seconds when caught up, and every minute each
server checks replication for the alerts above.

Plugins that make thumbnails and previews have them made as files are uploaded and asked for, and hourly for
files that lack them; one that makes streaming copies of videos has them made as files are uploaded and hourly,
never as they are asked for, as one may take hours. Daily, what nothing needs any more is removed. What they make
is in `derived/`, and counts in the quota of every shelf with a file that holds what it was made from
([Derived files](ByteShelf.Server/Derived/Derived.md)). So a shelf's usage can pass its quota without an upload:
when the files already there gain thumbnails and previews, and when what is on disk is counted again, as it is at
every start and daily. Such a shelf takes no new uploads until it has room again; raise its quota or empty its
trash. A streaming copy may take up to 8 GiB, and there is no limit on all of them together, as there is on full
copies, so on a shelf without a quota `derived/` may grow to about the size of every video again, and after a
move that leaves `derived/` out, making them all again may take days. What a plugin does over files' contents it
does in a child process of the server's own executable (`--plugin-process`), one file at a time, ended when it has
had nothing to do for a minute: one a plugin for at most a minute a file, and one more for a plugin's streaming
copies, for at most 24 hours a file at the lowest CPU priority. Each may take 1.5 GiB of private memory, so a
plugin with both may take 3 GiB; memory they share, and that of processes they start, such as an encoder, comes on
top ([Processes](ByteShelf.Server/Plugins/Processes/Processes.md)).
