using ByteShelf.Server.Shared;
using EasyReasy.Auth;

namespace ByteShelf.Server.Connections
{
    /// <summary>
    /// How this server runs EasyReasy.Auth's OAuth 2.1 authorization server, through which an MCP client
    /// signs in as a user and becomes one of their connections: where it is, what clients connect to, and
    /// the page a user approves on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The issuer is the server's public address</b> (<see cref="PublicAddress.Absolute"/>, from
    /// <c>APP_BASE_URL</c>), which every link the server makes is on already, so the authorization server
    /// needs no setting of its own; the library wants its origin alone. The resource is <c>/mcp</c> there, the
    /// audience of every connection's access token. A connection's token is still accepted wherever a key is
    /// (<see cref="Access.Auth.ProgramCallerAuthenticationHandler"/>), whatever the path.
    /// </para>
    /// <para>
    /// <b>The lifetimes are set here</b> rather than left to the library's defaults, so a library release
    /// changing one changes nothing. An access token lasts 10 minutes; the connection is read again on every
    /// request, so ending it stops its token at once regardless. A refresh token lasts 30 days, renewed at
    /// each use, so a connection unused for 30 days asks its user to approve it again.
    /// </para>
    /// </remarks>
    public static class ConnectionAuthorizationServer
    {
        /// <summary>The web UI's consent page; the server sends a user's browser here with <c>?request=&lt;id&gt;</c>.</summary>
        public const string ConsentPagePath = "/connect";

        /// <summary>How long a connection's access token is valid.</summary>
        public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(10);

        /// <summary>How long a connection's refresh token is valid, each refresh issuing a new one for as long.</summary>
        public static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(30);

        /// <summary>How long a code can be redeemed once a connection is approved: also how long one approved waits for it.</summary>
        public static readonly TimeSpan AuthorizationCodeLifetime = TimeSpan.FromMinutes(1);

        /// <summary>The authorization server's options for a server at <paramref name="publicAddress"/>.</summary>
        public static OAuthServerOptions OptionsFor(PublicAddress publicAddress)
        {
            Uri address = publicAddress.Absolute;
            return new OAuthServerOptions
            {
                IssuerUrl = address.GetLeftPart(UriPartial.Authority),
                Resource = new Uri(address, Mcp.ServiceCollectionExtensions.Route.TrimStart('/')).AbsoluteUri,
                ConsentPageUrl = ConsentPagePath,
                AccessTokenLifetime = AccessTokenLifetime,
                RefreshTokenLifetime = RefreshTokenLifetime,
                AuthorizationCodeLifetime = AuthorizationCodeLifetime,
                AllowClientIdMetadataDocuments = true,
                // For MCP clients that register dynamically rather than identify themselves by a client ID metadata document.
                AllowDynamicClientRegistration = true,
            };
        }
    }
}
