# Connections

An MCP client (Claude, say) can reach `/mcp` without a key: its user signs in to ByteShelf through
OAuth and approves it, and it becomes one of their **connections**. It acts as that user on the shelves
they picked, each no further than the permission they picked there, and they can end it at any time.
Keys keep working beside it ([Access](../Access/Access.md), [Mcp](../Mcp/Mcp.md)).

## The authorization server (`ConnectionAuthorizationServer`)

EasyReasy.Auth's OAuth 2.1 authorization server, as the MCP authorization spec asks: protected resource
and authorization server metadata under `/.well-known/`, registration (`/oauth/register`), authorization
(`/oauth/authorize`), the consent page's request endpoints, token and revocation. The library does the
protocol: PKCE, one-use codes, refresh-token rotation with reuse detection, client ID metadata documents
and dynamic registration. ByteShelf supplies three things:

- **Where it is.** The issuer is the server's public address (`APP_BASE_URL`, `Shared/PublicAddress`),
  its origin alone; the resource, the audience of every access token, is `/mcp` there. Lifetimes are
  set here, where the store reads them too: an access token lasts 10 minutes, a refresh token 30 days,
  renewed at each use, and a code 1 minute. The store lists a connection while its newest refresh token
  lasts, and waits the code's minute before it deletes an approval that never got tokens. A public
  address that cannot be an OAuth issuer (plain http to another machine) turns connecting off: nothing
  of the authorization server is registered or mapped, a warning is logged at start, and keys work as
  before (`ConnectionsAvailability`), as passkeys turn off there.
- **The consent page**, `/connect?request=<id>` in the web UI (`ConnectPage`), where the signed-in user
  sees which app asks, picks shelves and approves or denies through the library's request endpoints;
  someone not signed in signs in first and comes back. Those endpoints are the library's, outside the API
  description, so the web client writes their answers' types out itself, and `ConnectionFlowTests` holds
  them to the names it reads.
- **The decisions** (`ConnectionGrantHandler`) and **the rows** (`OAuthServerStore`).

The audience names `/mcp` because that is the address an MCP client connects to, finds the protected
resource metadata for, and checks the metadata's resource against. The token is accepted wherever a key
is, though, not only there: `/mcp`'s tools reach the shelves by calling this server's own REST API with
the caller's credential (`CallerClientSource`), so a connection must work where a key does. The server is
the one protected resource it issues tokens for, so the wider acceptance lets no other resource's token
in.

Each of those calls carries the access token the client sent `/mcp`, which lasts 10 minutes and is not
renewed mid-call. A tool that makes many calls, such as one walking a large tree, can run past its expiry
and fail partway; the client then refreshes, and calling the tool again succeeds.

Registering a client and starting an authorization, which anyone may call, are held to the strict rate
limit tier; the token endpoint is on the global one, since one client's many users may share an address.

## Approval (`ConnectionGrantHandler.ApproveAsync`)

The consent page posts the shelves picked, each with a ceiling: `read`, `addOnly` or `readWrite`. At
least one, each once, each one the user reaches at that moment; anything else is refused with what to
fix. The connection is recorded under the authorization request's hash, so two approvals of the same
request at once (a double submit) name one connection, and only to the user who made it. Once the
library completes the request, it refuses any later approval itself. A new request is a
new connection, even from an app the user connected before: one user may connect the same app from two
machines.

The connection records the stamp of its user's password (`CredentialStamp`) that the approving session
was signed in with. An approval from a session signed in before the password last changed is refused:
the session is over, as it is everywhere else ([Users](../Users/Users.md)).

The tokens carry the connection's id and no role. What a connection may do is never read from its token.

## A connection as a caller

A connection is a third kind of caller (`ConnectionCaller`), beside a user and a key. On a shelf it was
given, what it may do is what both its ceiling there and its user's own access at that moment allow
(`ShelfAccess.ForConnection`). So a user who loses a shelf, or is lowered to `read`, takes their
connections with them, and an admin's connection reads and writes at most, never administers. On a shelf
it was not given it has no access at all, whatever its user has.

Its access token is accepted only where a key is: the shelf endpoints, `/mcp`, `GET /api/version/release`
and `GET /api/plugins`, through the program scheme (`ProgramCallerAuthenticationHandler`), which asks the
library's connection bearer scheme to validate the token and then reads the connection on every request
(`ShelfCallers.ForConnectionTokenAsync`): it must still exist, its user must still exist with the
password it was approved under, and the token must have been issued to that user and that client. So a
password change or reset ends every connection the user made before it, as it ends their sessions. The user-session scheme passes a connection's token
over, so the user and admin endpoints answer it 401. A token refused answers 401 with `invalid_token`,
which tells an MCP client to refresh.

Ending a connection deletes its refresh tokens, so the library refuses them as unknown. Every refresh
that gets past that reads the connection the same way, and is refused once its user is gone, their
password has changed, or the token was not issued to that user and that client.

The links a connection makes, share links and upload links alike, are recorded as made by it
([Links](../Links/Links.md)): they act as it, so they stop working while it may not do what they do.

## Its instructions over `/mcp`

As a key's ([Mcp](../Mcp/Mcp.md)), but with no `curl` command that sends a credential: the agent never
holds the connection's token, its client does. For a file too large for the tools, the instructions point
to `create_upload_link` and `share`, whose links need no credential.

## Connected apps (`ConnectionsController`, `ConnectionService`)

The signed-in user's own connections, for their account settings. A connection's token is refused here.

| Method and route | What it does |
|---|---|
| `GET /api/users/me/connections` | The user's connections that work, newest first: the app's name and client id, when it was approved and last got tokens, and its shelves with their ceilings. |
| `DELETE /api/users/me/connections/{id}` | Ends one at once by deleting it: its codes, refresh tokens and the links it made go with its row, and its access token is refused from the next request, which finds no connection. The reactions it gave stay, as they are its user's ([Reactions](../Reactions/Reactions.md)). 404 when the user has no such connection. |

A connection is listed from its first refresh token until its newest one expires, read from when it last
got tokens, so one lapsed is gone from the list before the sweep deletes it. One approved under an earlier
password is not listed either, as it no longer works. An approval whose code never
became tokens (the app never came back, its code was refused, or a denial in another tab won) is not
listed, and the store's sweep deletes it once its code could no longer be redeemed.

## Rows

`connection` holds one row per approval: its user, the request's hash, the client's id and name, when it
was approved, the stamp of the password its user was signed in with, and when it last got tokens (null until its first refresh token is stored; then at each
refresh). A connection that has a row works: ending one deletes its row, as deleting a key does, and
every reference to it cascades. `connection_shelf` holds its shelves with their ceilings. Deleting the
user deletes their connections, and deleting a shelf takes it from every connection.

`OAuthServerStore` keeps the library's rows in `oauth_client`, `oauth_authorization_request`,
`oauth_authorization_code` and `oauth_refresh_token`, only hashes of request ids, codes, tokens and client
secrets. A code and a refresh token name their connection, and go with it; one issued as its connection is
ended is not stored at all, so it is refused as unknown. Each call commits when it returns, as the
library requires; storing a refresh token records the connection's last use in the same transaction. The
store writes the `connection` rows only through `IConnectionRepository`.

An approval makes one code and one refresh token family, so the store ends the connection with them.
Whatever the library invalidates (a code or refresh token presented twice, a token the app revokes, a
grant revoked) deletes the connection, so its access token is refused from the next request rather than
at its expiry, and its user no longer sees it; no row is kept invalidated. The library sweeps expired rows
through the store, which then deletes a connection whose newest refresh token has expired, and an
approval that never got tokens once its code has. It deletes a client only once none of its rows is left.

None of this is in the change log: connections and the authorization server's rows are each server's
own, as its links are, so a replica has its own and serves connecting too
([Replication](../Replication/Replication.md)).
