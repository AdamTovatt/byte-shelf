# ByteShelf CLI

`byteshelf` works with a ByteShelf server from a terminal, and with `--mcp` serves the same file
operations to an agent as an MCP server. It is built on ByteShelfClient, and installs as a dotnet tool
or, on a machine without .NET, as a self-contained build through updaemon.

```bash
dotnet tool install -g ByteShelf.Cli
byteshelf login https://files.example.com/ --email me@example.com
byteshelf put receipt.pdf receipts:/2026/
byteshelf ls receipts:/2026
byteshelf get receipts:/2026/receipt.pdf ~/Downloads
```

On a machine without .NET, install it with updaemon 1.2 or later instead, which keeps it updated from
this repository's `cli-v` releases, each a self-contained build for every
[platform released](https://github.com/AdamTovatt/byte-shelf/blob/master/DEPLOYMENT.md#releases):

```bash
updaemon install byteshelf-cli --from github:AdamTovatt/byte-shelf@cli-v
```

This installs the `byteshelf` command. `updaemon install byteshelf` is the server, whose command is
`byteshelf-server`.

`byteshelf help` lists every command with its options; this page covers the main ones. A place on a
shelf is written `shelf:/path`; `shelf` alone is its root. Commands take a path without saying whether it is a file or a directory, as a shell's do.
`--json` prints a result as the server's JSON, for scripts, and prints nothing for a command without
one (such as `restore`). `--` ends the options, for a path that starts with `--`.

`find` searches under a directory by text in a file's name or description, and by `--type`,
`--min-size` and `--max-size`, `--created-from` and `--created-before`, `--updated-from` and
`--updated-before`, `--sha256`, `--has-description` or `--no-description` (the files still to
describe), and `--reaction` or `--my-reaction` (the files anyone, or you, gave that reaction); a file must
meet every one given. The text also matches the title or camera the server
read from a file's contents and the fields plugins declare to be searched, and `--taken-from` and
`--taken-before`, `--has-gps`, `--min-duration` and `--max-duration` (seconds), and `--min-pages` and
`--max-pages` ask what else it read: when a photo or video was taken, whether it carries a GPS position,
how long it plays, and a PDF's pages.
Encrypted files carry none. `--plugin-field` asks about a field the server's plugins declare, and may be
given up to 20 times: `notes.rating` (has one), `'!notes.rating'` (has none), `notes.rating=3..5` (both
included), `notes.due=2026-01-01..2026-02-01` (from the first and before the second, each a UTC date or a time
with an offset, such as `2026-01-01T10:00Z`), `notes.caption~apple` or `notes.done=true`. `find` answers a
page at a time (`--limit`, 100 by default) and ends a page that has more after it with the `--after` to pass. Quote a type family, as in
`--type 'image/*'`, or the shell expands it. A time without an offset, such as `2026-03-01`, is
local time. `find-duplicates` takes the same options and lists the files `find` would find that
have exactly the same contents, in groups, most repeated bytes first; only files under the
directory count, encrypted and empty files are left out, and `--limit` counts groups.
`stat` shows what was read, the fields plugins declare and who gave each reaction, with a file's record
(`stat --json` prints the record alone, as the server answers it). `describe` sets one description on the files named before it (`describe
docs:/a.pdf /b.pdf "Signed"`) and `describe --clear` removes theirs; `put --description` stores one
with the file. `react` gives the files named before it a reaction as you (`react docs:/a.jpg /b.jpg love`), one
of `love` ❤️ (a favourite), `good` 👍 (a keeper), `bad` 👎 (not worth keeping), `funny` 😂, `toLookAt` 👀 (to look
at later) and `done` ✅ (dealt with), in any case; `unreact` takes yours back. Any access to a shelf, read-only
included, may react (a replica takes no reactions, as it takes no changes), and `ls`, `find` and `stat` show each kind's count, marked `(yours)` where you gave it.
`share` prints a link that shares a file or a folder without
signing in, for 24 hours or the `--expires` given (`30m`, `12h`, up to `7d`), and the link's id. A
file's link opens as the file, or with `--opens page` as a page that shows it with a Download button; a
folder's opens as a page where its holder browses, views and downloads what is under it.
`link list` shows a shelf's share and upload links that have not run out, with their ids: yours, or every
one on the shelf if you may write there. `link revoke` ends one by its id, under the same rule. A link
also stops working while whoever made it may no longer read the shelf (store there, for an upload
link).

`tree` lists everything under a directory by path, directories ending in `/`, at any depth or down
to `--depth` levels, a page at a time as `find` does. `put` given a local folder stores it and
everything in it, empty folders included, and `get` given a directory (or a shelf alone) saves it as a
local folder, both keeping the structure and placing a folder as `get` and `put` place a file. A file
or folder that cannot be moved, such as a path already taken without `--overwrite` or a symbolic link
(never followed), is left out and listed, the rest go on, and the command then fails with exit code 1.

A file is typed by its extension when `--type` does not say otherwise, and `get` checks what it
saves against the file's SHA-256, writing to a side file first, so a failed download leaves nothing
behind and replaces nothing. `get … -` is the exception: it writes to standard output as the bytes
arrive, so a mismatch is reported (exit code 1) only after they have gone out. Check the exit code
before trusting what was piped.

`encrypt` encrypts a file, or a folder and every file under it, with a password that never leaves
the machine, and `decrypt` removes it; either can be run again to finish one that stopped. Each file
keeps its id, and its old contents are deleted at once, never kept in the trash or on replicas (a
backup taken before still holds them, and a browser that showed them may keep them in its own cache);
a file changed since the run listed it is left out. A folder holding a file encrypted with another
password is refused before anything changes. Each file costs a
password derivation of about a second, and a run again checks each file already encrypted the same
way, so a large folder takes a while. Files put under an encrypted folder are encrypted with its
password, checked first, and `put --encrypt` encrypts a file elsewhere with a new one. `get` saves an
encrypted file as the age file it is stored as, which `age -d` opens, unless `--decrypt` or a
`--password-file` asks to decrypt it: saved into a local folder it gets `.age` added to its name, and
saved to a named file or `-` it is written there as it is. A folder's encrypted files are saved the
same way, as `.age` files, and a folder's password is checked first. `share` refuses an encrypted
file or folder, since a link would hand out bytes only the password opens, and a folder's link leaves out
what is encrypted under it. The password is read from the
terminal without echo, a new one twice, or from the next line of standard input when one is piped
in, or from the first line of `--password-file`; never from an argument. `put -` reads the file from
standard input, so a password it needs must come from `--password-file`. A lost password cannot be
recovered.

`mkdir` creates a directory with any missing parents, `rm` moves a file or a directory to the trash,
`trash` lists what can be restored, `restore` brings a deletion back, and `empty-trash` deletes the
trash for good. `get-deleted` saves what a deletion took without restoring it, as `get` saves (a
directory as a folder with the paths it had, an encrypted file decrypted with `--decrypt`, its
password checked against the folder it was stored in); `--path` saves only the file or directory it
took at that path. It works on a replica, which keeps a file purged on its primary for its own
restore window. `mv` moves or renames within the shelf: its new path is written as a path, or as
`shelf:path` naming the same shelf, and another shelf is refused. Given several paths, as in
`mv docs:/a.pdf /b.pdf /archive`, or a new path ending in `/`, it moves each into that directory,
keeping its name. `mv`, `describe`, `react` and `unreact` act on each path on its own, in order, print a line per path,
and fail when any was refused, after doing the rest. A colon before any `/` is read as
following a shelf name, so a name holding a colon is written starting with `/`: `/a:b`, as `a:b`
names the shelf `a`. `shelves` lists the shelves you can reach and `whoami` says who commands act as.
`version` prints the CLI's version and, when signed in, the server's; when the server cannot be
asked (unreachable, or the login no longer works) it says why and fails, so a script can tell.

## Shelves, users and keys

Admins also run these, as `byteshelf help` lists them: `shelf create`, `shelf update` and
`shelf delete`; `users`, and `user create`, `user admin`, `user no-admin` and `user delete`; `grants`,
`grant` and `revoke` for a user's access to a shelf; and for keys, `keys <shelf>` (the keys working
on a shelf, each with all its shelves), `key create <shelf> <name> <access>` (its secret is shown
once), `key grant <key-id> <shelf> <access>` (give a key another shelf, or change its access there),
`key ungrant <key-id> <shelf>` (take a shelf from a key, which goes with its last shelf) and
`key delete <key-id>` (delete a key from every shelf). `passwd` changes your own password and is for
anyone signed in as a user.

Replication is an admin's too: `replication` shows the replicas and how many changes each is behind,
or the primary this server follows; `replication code` makes a pairing code; `replication follow
<code> --name <name>`, run against a server without shelves, makes it a replica of the code's primary
(its users are replaced by the primary's, so sign in again with one of those); `replication forget
<replica>` unpairs a replica by id or name; and `replication promote` makes a replica take writes.

## Signing in

`byteshelf login <server> --email <email>` signs in as a user, and `byteshelf login <server> --key`
uses a shelf key. The password or key is read from the terminal without echo, or from the first line
of standard input when one is piped in; never from an argument, which would land in the shell's
history. `byteshelf logout` ends the session on the server and forgets the login.

The login is kept in `byteshelf/config.json` in the user's config folder (`$XDG_CONFIG_HOME` when it
is an absolute path, else `.config` in the home folder, on Linux and macOS; `%APPDATA%` on Windows),
readable only by its owner; the folder is made when first needed. `BYTESHELF_CONFIG` names
another file, and a command that reads or writes the login needs it when there is no config folder.
`BYTESHELF_URL` and `BYTESHELF_KEY` override the file, so a program or an agent can use a key with no
login: both together name a server and its key, and `BYTESHELF_KEY` alone uses the key with the kept
server.

A kept session is shared by every `byteshelf` process, MCP servers included. A refresh token works
once, so every renewal happens with the config file locked and first takes up tokens another
process renewed to. Each command and tool call reads the login afresh, so a running MCP server
follows a login or logout made elsewhere.

## As an MCP server

```bash
claude mcp add byteshelf -- byteshelf --mcp
```

The tools are the same ones the server serves at `/mcp` to a shelf key (see the root README); this
server runs them on the agent's own machine, so they can also move local files and folders. Both
send instructions saying what ByteShelf is and how the tools fit together.

It signs in as the CLI does, and its tools cover shelves, files, directories and the trash: listing a
directory or its whole tree, searching, finding duplicates, uploading a local file, text or base64 (up to 256 KiB) given
in the call, or a whole local folder, describing a file, sharing one by a link (not marked
read-only, so a host asks first: the link hands the file on), making a link someone can send one
file to with `curl`, downloading a file to a local file, as
text (UTF-8, up to 256 KiB) or as an image the agent sees (PNG, JPEG, GIF or WebP, up to 1 MiB;
a larger image is saved with localPath, since only the server's `/mcp` shows previews), or
a whole directory to a local folder, moving, deleting, restoring and emptying the trash, and reading
what a deletion took without restoring it (`download_deleted`). A tool's
`shelf` can be left out when the login reaches only one shelf, as a key given one shelf does. Local paths
must be absolute, since the server's working folder is not the agent's. Signing in, users, grants
and keys stay on the command line, since they carry passwords and secrets an agent's transcript
should not hold.

## A skill for agents

[`skills/byteshelf`](https://github.com/AdamTovatt/byte-shelf/tree/master/skills/byteshelf) teaches
an agent with only a shell to use `byteshelf`. For Claude Code, copy that folder to
`~/.claude/skills/byteshelf/` for every project, or to `.claude/skills/byteshelf/` in one project.

## Exit codes

- `0`: done.
- `1`: the server refused or could not be reached, a download did not match its SHA-256 (with
  `get … -`, after the bytes were written), an encrypted file is damaged, a local file could not be
  read or written, a folder transfer left anything out, or another command held the config for 30
  seconds.
- `2`: the command was given wrongly or cannot run as things are: before signing in, a local file
  or folder that is missing, a file that exists when `get` of that one file was not asked to
  overwrite it, or a wrong password.
- `130`: interrupted with Ctrl+C. A second Ctrl+C ends the process at once.
