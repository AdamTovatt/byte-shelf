using ByteShelf.Tools;
using ByteShelf.Server.Access.Auth;
using ByteShelfClient;
using ByteShelfClient.Http;

namespace ByteShelf.Server.Mcp
{
    /// <summary>
    /// The client an MCP tool call acts through on the server: this server's API, with the credential the
    /// call was authenticated with, as it was presented (a key in its header, or a bearer token: a key or a
    /// connection's access token). It reaches the API at an address of its own, so a link the API answers
    /// relative (no <c>APP_BASE_URL</c>, see <see cref="Shared.PublicAddress"/>) is put on the address the
    /// agent called <c>/mcp</c> at instead (its <c>Host</c> header as sent, which a proxy in front passes
    /// on), where the person the agent hands it to can open it too.
    /// </summary>
    internal sealed class CallerClientSource : IShelfClientSource
    {
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly SelfApi _selfApi;

        public CallerClientSource(IHttpContextAccessor httpContextAccessor, SelfApi selfApi)
        {
            _httpContextAccessor = httpContextAccessor;
            _selfApi = selfApi;
        }

        public Task<IByteShelfClient> OpenAsync(CancellationToken cancellationToken)
        {
            // /mcp is reached only by a program that authenticated, so the request carries its credential.
            HttpContext httpContext = _httpContextAccessor.HttpContext
                ?? throw new InvalidOperationException("An MCP tool ran outside the request that called it.");
            ProgramCredential credential = ProgramCallerAuthenticationHandler.GetCredential(httpContext)
                ?? throw new UsageException("Send a shelf key or a connection's access token, as the bearer token.");

            ByteShelfCredentials credentials = credential.Kind switch
            {
                ProgramCredentialKind.Key => new ShelfKeyCredentials(credential.Value),
                ProgramCredentialKind.Bearer => new BearerTokenCredentials(credential.Value),
                _ => throw new InvalidOperationException($"No credentials are defined for a {credential.Kind} credential."),
            };

            ByteShelfHttpClientOptions options = new ByteShelfHttpClientOptions { LinkBaseAddress = CalledAt(httpContext.Request) };
            return Task.FromResult<IByteShelfClient>(new ByteShelfHttpClient(_selfApi.CreateClient(), credentials, options));
        }

        /// <summary>The server's root as the caller reached it, ending in <c>/</c>.</summary>
        internal static Uri CalledAt(HttpRequest request)
        {
            return new Uri($"{request.Scheme}://{request.Host.ToUriComponent()}{request.PathBase.ToUriComponent()}/");
        }
    }
}
