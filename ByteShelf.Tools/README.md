# ByteShelf.Tools

What the `byteshelf` command line and both MCP servers do with a shelf, written once on
ByteShelfClient. Built into `ByteShelf.Cli` and `ByteShelf.Server`, not published on its own.

## The operations

Shared by the CLI's commands and the MCP tools, so a person and an agent get the same behaviour and
the same words:

| Type | What it does |
|---|---|
| `ShelfLocation` | A place on a shelf, `shelf:/path` or `shelf` alone for its root. |
| `Entries` | A file or directory by path, whichever is there. |
| `Transfers` | Moving one file between a local file or stream and a shelf; a download is checked against its SHA-256 and written to a side file first. |
| `FileSource` | Where a file's contents, and what plugins made of them, are read from: the shelf as it is, or one deletion in its trash, for the CLI's `get-deleted` and MCP's `download_deleted`. |
| `FolderTransfers` | Moving a whole local folder or shelf directory. An entry that cannot move is left out and listed; a refusal that would fail every entry (signed out, no permission, over quota, a replica, the server out of reach) stops the transfer. Symbolic links are never followed. |
| `Encryptor` | A password to encrypt with and its scrypt work factor, which `Transfers` and `FolderTransfers` take to encrypt on the way up. |
| `EncryptedFiles` | What a download does with an encrypted file: saves it as the age file it is (named `.age` when the download picks the name), decrypts it with a password, or leaves it out. |
| `Encrypting` | Encrypting and decrypting what is stored, in place, for the CLI's `encrypt` and `decrypt`: a directory first, then each file swapped for its encrypted or decrypted contents, keeping its id. Run again, it finishes a run that stopped. |
| `LinkLifetimes` | A link's lifetime as written: `30m`, `12h`, `7d`. |
| `PermissionNames` | The words for permissions. |
| `Replicas` | A replica named by id or name, for the CLI's `replication forget` and the server's `--forget`; none or several sharing the name is refused with where they are listed. |
| `TextFormat` | How results read as text, in the terminal and in answers to an agent. |
| `Failure` | What to say when something fails, ending with the server's error code. |
| `UsageException` | A command or tool call given wrongly, or one that cannot run as things are. |
| `IShelfClientSource` | Where an operation gets its client: the CLI's login, or on the server the caller's key. |

## The MCP tools (`ByteShelf.Tools.Mcp`)

`ByteShelfMcpTools` is the one set of tools: `byteshelf --mcp` serves it over stdio, the server at
`/mcp` over HTTP ([Mcp](../ByteShelf.Server/Mcp/Mcp.md)).

- Each tool is marked with `ToolNeedsAttribute`: whether it reads, adds, writes or needs an admin,
  whether it changes the shelf although reading is all it needs (`react`), and whether it works only
  on the agent's own files. The server offers a key only the tools its
  access allows, and a tool without the mark to no one.
- `ToolHost` says where the tools run. On the agent's machine a tool takes a local path; on the
  server it refuses one, since the server cannot reach the agent's files. The server's host also
  carries the types its plugins make previews for agents from (`ToolHost.PreviewedTypes`).
- `upload_file` takes text or base64 of up to `MaxInlineBytes` (256 KiB), and `download_file`
  answers text up to the same size: what an agent can carry in its own context. It answers a PNG,
  JPEG, GIF or WebP of up to `MaxInlineImageBytes` (1 MiB) as image content the model sees. Only a
  file stored as one of those four kinds is read past 256 KiB. On a host with previews, any other
  file of their types comes as what the server's plugin makes of it for agents, read with
  `IShelfClient.OpenDerivedAsync` and waited for (`AgentPreviews`), with where to get it whole; one
  there is none of gets only the pointer. Through the CLI an agent saves a larger image with
  `localPath` and looks at it there.
  Anything else moves as a local file, through the API, or by a link: `share` to fetch one or hand a file or folder to a person,
  `create_upload_link` to have one sent in, answered with the `curl` command that sends it. Both
  answer the link's id; `list_links` shows the links that have not run out and `revoke_link` ends
  one.
  `list_links` and `revoke_link` need only `Read`, as anyone may revoke their own links, so a
  replica offers them too.
- `get_info` shows the fields plugins declare, a text of them up to `MaxFieldTextLength` (1,000 characters);
  `byteshelf stat` shows it whole.
- The tools never take a password: `download_file` refuses an encrypted file, and a directory
  download leaves encrypted files out (`EncryptedFiles.LeftOut`) and lists them.
- Every tool working on one shelf takes `shelf` last and optional: left out, it is the only shelf
  the caller reaches. A caller reaching several (a user, or a key given several shelves) names it.
- `RequiredArguments` is a call-tool filter both servers add, so a call missing a required argument
  is answered naming it rather than with the SDK's bare "An error occurred invoking".
- `ToolInstructions` is what both servers tell an agent when it connects. What `download_file` does with a file
  it does not answer as it is depends on the host, so `OtherFilesOn` says it there and at the end of the tool's
  description, which `WithByteShelfTools` completes as it registers the tools. Tests check what each
  server actually sends: the stdio server's instructions name every tool except the admin-only
  `create_shelf`, and `/mcp`'s name every tool it offers a read-write key. Other tests check that the
  limits the instructions and the tool descriptions state match the constants they come from.
- A failure reaches the agent as the tool's error text, ending with the error code in parentheses.
