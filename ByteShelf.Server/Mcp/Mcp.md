# Mcp

The server's MCP endpoint and what it tells agents. The tools themselves are in `ByteShelf.Tools`
([its README](../../ByteShelf.Tools/README.md)), the one copy `byteshelf --mcp` serves too.

## `/mcp`

MCP over Streamable HTTP, served statelessly: every request stands alone, so any instance can answer
it and nothing is kept between calls. It is open to programs only (the `McpCaller` policy runs the
program scheme and nothing else), which come one of two ways:

- With a **shelf key** as the bearer token, which is what MCP clients send, or in `X-Api-Key`. An
  admin makes the key, in the web UI's shelf settings or with `byteshelf key create`, and pastes it
  into the client.
- As a **connection**: the client signs in through OAuth, its user picks the shelves it may reach and
  approves it, and it sends the access token it was given
  ([Connections](../Connections/Connections.md)). A client that calls `/mcp` without a token is
  answered 401 with a `WWW-Authenticate` naming this server's protected resource metadata, which is
  how it finds where to sign in. That metadata is served only while connecting is on, which needs an
  `APP_BASE_URL` that can be an OAuth issuer.

No credential, a key or token that is not one, or a user's session answer 401.

For each request `McpCallerSetup` builds what the caller is offered. A caller that reaches no shelf
at that moment (a key that lost its last since it signed in, or a replica holds it before its grant's
entry; a connection whose user lost access to every shelf it was given) is refused with 403
`permission_denied`:

- **Tools**: each is marked with what it needs (`ToolNeedsAttribute`): read, add, write or admin, and
  whether it works only on the agent's own files. The need maps to a `ShelfOperation`, and the
  caller's `ShelfAccess` on each of its shelves from `ShelfAccessResolver` decides, as it does for the
  API: a tool is offered when any of them allows it, so a caller reading one shelf and adding to
  another gets the reading and adding tools, and the API refuses a call per shelf as for any request.
  No caller here gets the admin ones (creating shelves): a key never administers, and an admin's
  connection is held to read-write. A replica offers only the tools that need read access and change
  nothing on the shelf: `share` and `revoke_link` among them, which write only the replica's own
  links, never replicated (see [Replication](../Replication/Replication.md)), and not `react`, which
  reading is enough for but which changes the shelf (`ChangesShelf`). Local-file tools
  (`upload_folder`, `download_directory`) are offered only where `ToolHost` reaches the agent's
  files, which this server does not. A tool without the mark is offered to no one, and a test checks
  every tool has one.
- **Instructions**: what ByteShelf is and how the tools fit together (`ToolInstructions`), the
  server's release (every caller here holds a key or is a user's connection, so may know it; see
  [Version](../Version/Version.md)), how it reached the server (with a shelf key, or through a
  connection its user approved), each shelf it reaches by name with its access (one with one is told
  every tool works on it when shelf is left out; one with several, to give the shelf), that the server
  cannot reach the agent's files, and how to move a file too large for a tool call. A key is given
  `curl` commands that stream a file with the key, on `APP_BASE_URL` or else the address the agent
  called `/mcp` at: down for every key, and up too onto a shelf whose access allows storing, never on
  a replica. A connection's token is the client's own, which its shell never holds, so a connection is
  given no credentialed `curl`: it is pointed to `share` to fetch a file and, where it may store, to
  `create_upload_link` to send one. A test checks they name every tool offered.

## Acting through the API

A tool call runs `ByteShelfMcpTools`, which act through `IByteShelfClient` as they do in the CLI.
Here the client is `ByteShelfHttpClient` on this server's own REST API (`SelfApi`), sending the
caller's own credential, its key or its connection's token (`CallerClientSource`). So every access check, the replica's read-only rule, quotas and the change log apply
to a tool call exactly as to the same request made directly, and there is no second path into the
services to keep in step. The server calls itself at the first plain-HTTP address Kestrel is bound
to, as bound: a server bound to a single interface's address is called there, since loopback may
not be listening. A listen-on-everything host (`+`, `*`, `0.0.0.0`, `[::]`) is called at loopback.
HTTPS is never used: the certificate would not name the address called. A server with no plain-HTTP
address (HTTPS or a Unix socket only) cannot run its tools, and says so. A link `share` makes is
never on the address the server called itself at: the API answers it on `APP_BASE_URL` when that is
set (`Shared/PublicAddress`), and otherwise (Development) `CallerClientSource` puts it on the
address the agent called `/mcp` at, by its `Host` header as sent (`X-Forwarded-Host` is not
believed: nothing outside Development reads the host). Either way the person the agent hands it to
can open it.

A caller reaching one shelf may leave every tool's `shelf` out, meaning that shelf (the tools take the
only shelf a caller reaches); `list_shelves` shows the shelves a caller reaches. A call missing an
argument the tool requires is answered naming it (`RequiredArguments`), not with the SDK's bare "An
error occurred invoking".

A local path means nothing on the server, so a tool given one (`upload_file`'s `localPath`,
`download_file`'s) refuses it and says to give the contents instead: `upload_file` takes text or a
binary file as base64, each up to 256 KiB, a size an agent can carry in its own context.
A file larger than `upload_file` takes goes the other way through `create_upload_link`, whose link
the agent's shell (or a person) sends it to with `curl -T`; the link acts as its maker, checked again
when it is used, and is put on the same address a `share` link is.

`download_file` answers text of up to 256 KiB, and a PNG, JPEG, GIF or WebP image of up to 1 MiB as
image content the agent sees. Any other file of a type an installed plugin makes previews for agents from
(its `agent` derived file, [Derived files](../Derived/Derived.md)), of any size, comes as that, read through
the API as everything else is (`AgentPreviews`), with how to get it whole: make a link with `share` and
fetch it with `curl`. A preview that is being made is waited for, at most 30 seconds; then the tool says to call
again. For anything else, an image without such a plugin and a plugin that cannot run included, it says why and
to make that link. The
instructions and `download_file`'s description say which types come as previews on this server
(`ToolHost.PreviewedTypes`).

A password never goes through a tool call, so the tools leave encrypted files alone: `download_file`
refuses one saying so, `download_directory` leaves them out, and the server refuses links to them and
plain files under an encrypted directory.

## `/llms.txt`

Open to anyone, built in from `Mcp/llms.txt`: what ByteShelf is, and how an agent reaches it over
MCP, the CLI and the API.
