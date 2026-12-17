# ByteShelf

A self-hosted file store shared by several apps and people. Apps keep their own records (which
receipt belongs to which transaction) and hand the bytes to a shelf; people browse the same shelves
in the web UI.

## Projects

| Project | What it is |
|---|---|
| `ByteShelf.Server` | The ASP.NET Core server (net10.0). |
| `ByteShelfCommon` | The shared contract (net8.0, AOT-compatible): request and response types, path and shelf-name rules, source-generated JSON. Published as the `ByteShelfCommon` NuGet package. |
| `ByteShelfClient` | The client library (net8.0, AOT-compatible): `IByteShelfClient` over HTTP, and in memory for an app's tests. Published as the `ByteShelfClient` NuGet package. |
| `ByteShelf.Plugins` | What a plugin's server assembly is written against (net10.0): the interface it implements, the one it registers through, and those its reader of files' contents and its maker of derived files implement and are given. Not published. |
| `ByteShelf.Plugins.Testing` | What plugins' tests take their makers' files with, by the server's rules: the kinds asked for, once each, within their sizes. Not published. |
| `byteshelf.client` | The web UI (React, TypeScript, Vite): browse and upload to the shelves you reach; for admins, shelves, users, access, keys and replication. The server serves its build. |
| `plugins` | The plugins released with the server ([plugins/README.md](plugins/README.md)). |
| `ByteShelf.Cli` | The `byteshelf` dotnet tool (net10.0): the command line, and with `--mcp` an MCP server for agents. Published as the `ByteShelf.Cli` NuGet tool package, and as self-contained builds in its `cli-v` GitHub releases, which updaemon installs. |
| `ByteShelf.Tools` | The file operations the CLI's commands and the MCP tools share, and the MCP tools themselves (net10.0), one copy for both MCP servers: the CLI's over stdio and the server's at `/mcp`. Built into both, not published on its own. |
| `ByteShelf.Server.Tests`, `ByteShelfCommon.Tests`, `ByteShelfClient.Tests`, `ByteShelf.Cli.Tests`, `plugins/images/server.tests`, `plugins/video/server.tests` | xUnit tests; the server's include the client contract, run against both clients, and the CLI's login against the server, and load `ByteShelf.Server.Tests.Plugin`, a plugin of their own, and the images plugin. |

## The root folder

One folder, named by `BYTESHELF_ROOT`, holds the whole instance:

```
<root>/
  byteshelf.db              the SQLite database: shelves, directories, files, users, the change log
  objects/ab/cd/<sha256>    file contents, stored whole and never modified
  staging/                  uploads in progress
  derived/                  what plugins made from file contents, made again when it is gone, and where their processes work
  keys/                     secrets the server generates for itself (jwt-secret)
```

Nothing lives outside it, so a zip of a stopped server's root is a complete copy; `--backup` writes a
consistent one from a running server, leaving out uploads in progress and `derived/`. Every object is named by its
SHA-256, so `sha256sum` verifies it, and identical contents are stored once.

## Concepts

- A **shelf** holds files: one storage place with its own directories and quota, made per purpose.
- A **user** signs in with email and password, or with a passkey they added, and is given read or read-write access to shelves.
  Admins create shelves and users and reach every shelf.
- A **key** lets a program use the shelves an admin gives it, each with read, add-only (store new
  files, never overwrite or delete) or read-write. It is sent in the `X-Api-Key` header or as a
  bearer token.
- Files live in real **directories** and are addressed by path (`/invoices/2026/march.pdf`) or id.
- A delete moves things to the **trash**, restorable for 30 days by default, then purged; anyone
  with write access can empty a shelf's trash sooner.
- A file or a directory can be **encrypted** with a password in a client, so the server holds only
  its encrypted contents ([Encryption](ByteShelf.Server/Storage/Storage.md#encryption-shelfencryption)).

## Running it

```bash
dotnet build ByteShelf.slnx
dotnet test ByteShelf.slnx
BYTESHELF_ROOT=./dev-root INITIAL_ADMIN_EMAIL=admin@example.com INITIAL_ADMIN_PASSWORD=change-me \
  ASPNETCORE_ENVIRONMENT=Development dotnet run --project ByteShelf.Server
```

Building the server restores the web UI's packages, so it needs Node.js and npm as well as the
.NET SDK. Building the [video plugin](plugins/video/README.md) downloads its ffmpeg from GitHub once, so the
first build needs the network. The .NET tests need nothing more, on a platform the
[images plugin](plugins/images/README.md) is for: each makes a root folder of its own under the test
output. The video plugin's tests that run ffmpeg are skipped on any platform but Linux x64 and arm64.
The web UI's own tests are in [byteshelf.client](byteshelf.client/README.md).

For the web UI while developing, copy `ByteShelf.Server/Properties/launchSettings_git.json` to
`launchSettings.json` beside it and `dotnet run --project ByteShelf.Server`: the server starts the
Vite dev server and forwards to it. A published server serves the UI's production build itself.
remote-claude's dev server button runs the same thing from `remote-claude.json`, so it needs
`launchSettings.json` copied first too.

The CLI runs from source the same way, against a running server. With the `dotnet run` above the
server is at `http://localhost:5000/` and the password is `change-me`; with `launchSettings.json`
copied it is at `http://localhost:5190/` and the password is `changemenow`:

```bash
dotnet run --project ByteShelf.Cli -- login http://localhost:5000/ --email admin@example.com
dotnet run --project ByteShelf.Cli -- shelves
```

## For agents

- **MCP on the server**: `https://<server>/mcp`, Streamable HTTP. It names the shelves the client
  reaches and offers only the tools its permissions there allow ([Mcp](ByteShelf.Server/Mcp/Mcp.md)).
  A client connects one of two ways:
  - **By signing in**: give it the address alone, for example `claude mcp add --transport http
    byteshelf https://files.example.com/mcp`. It sends you to the server to sign in, pick the shelves
    it may reach and what it may do on each, and approve it; it then acts as you there, never with
    more than you may do, and renews its own tokens. Settings lists the apps connected this way and
    disconnects them ([Connections](ByteShelf.Server/Connections/Connections.md)). This needs the
    server's `APP_BASE_URL` to be HTTPS, or plain HTTP to its own machine
    ([DEPLOYMENT.md](DEPLOYMENT.md#mcp)).
  - **With a shelf key** as the bearer token, for a program no one signs in for: `claude mcp add
    --transport http byteshelf https://files.example.com/mcp --header "Authorization: Bearer bsk_..."`.
- **MCP on the agent's machine**: `byteshelf --mcp`, the same tools over stdio, plus local files and
  folders ([the CLI](ByteShelf.Cli/README.md)).
- **`/llms.txt`** on every server says what ByteShelf is and how to reach it.
- **[skills/byteshelf/SKILL.md](skills/byteshelf/SKILL.md)** teaches an agent the `byteshelf` command
  line.

## Documentation

- [DEPLOYMENT.md](DEPLOYMENT.md): installing, environment variables, reverse proxy, plugins, replicas, backups, deleted data.
- Server domains: [Storage](ByteShelf.Server/Storage/Storage.md), [Shelves](ByteShelf.Server/Storage/Shelves.md),
  [Shares](ByteShelf.Server/Shares/Shares.md), [Links](ByteShelf.Server/Links/Links.md),
  [Access](ByteShelf.Server/Access/Access.md), [Change log](ByteShelf.Server/ChangeLog/ChangeLog.md),
  [Users](ByteShelf.Server/Users/Users.md),
  [Jobs](ByteShelf.Server/Jobs/Jobs.md), [Email](ByteShelf.Server/Email/Email.md),
  [Invalidation](ByteShelf.Server/Invalidation/Invalidation.md), [Version](ByteShelf.Server/Version/Version.md),
  [Replication](ByteShelf.Server/Replication/Replication.md), [Backup](ByteShelf.Server/Backup/Backup.md),
  [Mcp](ByteShelf.Server/Mcp/Mcp.md), [Connections](ByteShelf.Server/Connections/Connections.md), [Metadata](ByteShelf.Server/Metadata/Metadata.md),
  [Reactions](ByteShelf.Server/Reactions/Reactions.md),
  [Plugins](ByteShelf.Server/Plugins/Plugins.md),
  [Plugins' processes](ByteShelf.Server/Plugins/Processes/Processes.md), [Derived files](ByteShelf.Server/Derived/Derived.md).
- [ByteShelfCommon](ByteShelfCommon/README.md), [ByteShelfClient](ByteShelfClient/README.md),
  [the CLI and MCP server](ByteShelf.Cli/README.md), [the shared operations and MCP tools](ByteShelf.Tools/README.md),
  [the web UI](byteshelf.client/README.md), [the plugins made here](plugins/README.md).

## License

The server, the CLI, the MCP tools, the web UI and the plugins are GPL-3.0-only ([LICENSE](LICENSE)); the images
plugin comes with libraries of other licences (`Magick.NET.Notice.txt` in it), and the video plugin with a GPL
build of ffmpeg, libx264 among its libraries (`LICENSE.txt` and `BUILD.txt` beside it). The libraries an app
or a plugin's server assembly builds against, ByteShelfClient, ByteShelfCommon and ByteShelf.Plugins, are MIT
([ByteShelfClient/LICENSE](ByteShelfClient/LICENSE), [ByteShelfCommon/LICENSE](ByteShelfCommon/LICENSE),
[ByteShelf.Plugins/LICENSE](ByteShelf.Plugins/LICENSE)).
