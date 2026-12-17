using System.Security.Claims;
using System.Text.Encodings.Web;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Services;
using ByteShelfCommon;
using EasyReasy.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.JsonWebTokens; // JwtRegisteredClaimNames, to read a token's sub
using Microsoft.Net.Http.Headers;

namespace ByteShelf.Server.Access.Auth
{
    /// <summary>
    /// Authenticates a program: a request presenting a shelf key, in <see cref="ShelfKeys.HeaderName"/> or
    /// as a bearer token starting <see cref="ShelfKeys.SecretPrefix"/>, or a connection's access token as the
    /// bearer token. Either is looked up on every request, so a deleted key or an ended connection stops
    /// working at once. The caller it finds, and the credential as presented, are kept for the request
    /// (<see cref="GetCaller"/>, <see cref="GetCredential"/>). A request presenting neither is left to the
    /// other schemes.
    /// </summary>
    /// <remarks>
    /// A connection's token is signed with a key of EasyReasy.Auth's own, which only its connection bearer
    /// scheme (<see cref="OAuthConnectionDefaults.AuthenticationScheme"/>) validates; this handler asks that
    /// scheme, then reads the connection the token names. It runs only where the program scheme does, so a
    /// connection reaches exactly what a key does.
    /// </remarks>
    public class ProgramCallerAuthenticationHandler : AuthenticationHandler<ProgramCallerAuthenticationOptions>
    {
        private const string BearerPrefix = "Bearer ";

        private static readonly object CallerItem = new object();
        private static readonly object CredentialItem = new object();

        private readonly IShelfKeyService _keyService;
        private readonly ShelfCallers _callers;
        private readonly IOptionsMonitor<JwtBearerOptions> _bearerOptions;
        private readonly IOAuthConnectionTokenCheck _connectionTokens;

        public ProgramCallerAuthenticationHandler(
            IOptionsMonitor<ProgramCallerAuthenticationOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder,
            IShelfKeyService keyService,
            ShelfCallers callers,
            IOptionsMonitor<JwtBearerOptions> bearerOptions,
            IOAuthConnectionTokenCheck connectionTokens)
            : base(options, logger, encoder)
        {
            _keyService = keyService;
            _callers = callers;
            _bearerOptions = bearerOptions;
            _connectionTokens = connectionTokens;
        }

        /// <summary>Whether the request carries a key at all, valid or not.</summary>
        public static bool PresentsKey(HttpContext httpContext)
        {
            return httpContext.Request.Headers.ContainsKey(ShelfKeys.HeaderName) || BearerKeyOf(httpContext) != null;
        }

        /// <summary>
        /// Whether the request's bearer token is a program's rather than a user's session: a shelf key, or a
        /// token signed as a connection's (<paramref name="connectionTokens"/>). The session scheme refuses
        /// either outright. This only picks the scheme: each validates the token in full.
        /// </summary>
        public static bool SendsProgramBearer(HttpContext httpContext, IOAuthConnectionTokenCheck connectionTokens)
        {
            return BearerKeyOf(httpContext) != null || connectionTokens.IsConnectionToken(BearerOf(httpContext));
        }

        /// <summary>The program this request was authenticated as, a key or a connection, or null.</summary>
        public static ShelfCaller? GetCaller(HttpContext httpContext)
        {
            return httpContext.Items[CallerItem] as ShelfCaller;
        }

        /// <summary>The credential the request was authenticated with, as it was presented, or null.</summary>
        public static ProgramCredential? GetCredential(HttpContext httpContext)
        {
            return httpContext.Items[CredentialItem] as ProgramCredential;
        }

        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (PresentsKey(Context))
            {
                return await AuthenticateKeyAsync();
            }

            // Only a token signed as a connection's goes to the library's scheme: a user's session token is the
            // session scheme's, and checking it there too would fail, and log that, on every request a user makes.
            return Options.AcceptsConnections && BearerOf(Context) is string token && _connectionTokens.IsConnectionToken(token)
                ? await AuthenticateConnectionAsync(token)
                : AuthenticateResult.NoResult();
        }

        /// <summary>
        /// A 401 that points an MCP client at the protected resource's metadata, as the session scheme's does.
        /// A connection's token or a key this scheme refused says <c>invalid_token</c>, replacing the session
        /// scheme's challenge, which passed the token over and so knows nothing wrong with it: that is what
        /// tells an MCP client to refresh.
        /// </summary>
        protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            AuthenticateResult result = await HandleAuthenticateOnceSafeAsync();
            string challenge = _bearerOptions.Get(JwtBearerDefaults.AuthenticationScheme).Challenge;
            if (result.Failure != null)
            {
                Response.Headers.WWWAuthenticate = $"{challenge}, error=\"invalid_token\"";
            }
            else if (Response.Headers.WWWAuthenticate.Count == 0)
            {
                Response.Headers.WWWAuthenticate = challenge;
            }
        }

        private async Task<AuthenticateResult> AuthenticateKeyAsync()
        {
            StringValues header = Context.Request.Headers[ShelfKeys.HeaderName];
            string? bearer = BearerKeyOf(Context);
            ProgramCredential? credential = header.Count switch
            {
                0 => bearer == null ? null : ProgramCredential.Bearer(bearer),
                1 when bearer == null && !string.IsNullOrEmpty(header[0]) => ProgramCredential.Key(header[0]!),
                _ => null,
            };
            if (credential == null)
            {
                return AuthenticateResult.Fail($"Send the key once: in one {ShelfKeys.HeaderName} header or as the bearer token, not both.");
            }

            ShelfKey? key = await _keyService.FindBySecretAsync(credential.Value);
            if (key == null)
            {
                return AuthenticateResult.Fail("The shelf key is not valid.");
            }

            return Succeed(ShelfCaller.ForKey(key), credential, $"shelf-key:{key.Id:D}");
        }

        private async Task<AuthenticateResult> AuthenticateConnectionAsync(string token)
        {
            AuthenticateResult validated = await Context.AuthenticateAsync(OAuthConnectionDefaults.AuthenticationScheme);
            if (!validated.Succeeded)
            {
                // Expired, or not one the library signed. A failure, not no result, so the challenge says
                // invalid_token and an MCP client knows to refresh.
                return AuthenticateResult.Fail("The connection's token is not valid.");
            }

            ClaimsPrincipal principal = validated.Principal;
            ConnectionCaller? caller = await _callers.ForConnectionTokenAsync(
                principal.FindFirstValue(ProgramCallerAuthentication.ConnectionIdClaim),
                SubjectOf(principal),
                principal.FindFirstValue(EasyReasyClaimTypes.ClientId));
            if (caller == null)
            {
                return AuthenticateResult.Fail("The connection has ended.");
            }

            return Succeed(caller, ProgramCredential.Bearer(token), $"connection:{caller.Connection.Id:D}");
        }

        // Where the bearer puts the token's sub: mapped to a name identifier, or as it is, as EasyReasy.Auth's GetUserId reads it.
        private static string? SubjectOf(ClaimsPrincipal principal)
        {
            return principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
        }

        private AuthenticateResult Succeed(ShelfCaller caller, ProgramCredential credential, string name)
        {
            Context.Items[CallerItem] = caller;
            Context.Items[CredentialItem] = credential;

            ClaimsIdentity identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, name) }, Scheme.Name);
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
        }

        private static string? BearerKeyOf(HttpContext httpContext)
        {
            return BearerOf(httpContext) is string token && token.StartsWith(ShelfKeys.SecretPrefix, StringComparison.Ordinal) ? token : null;
        }

        private static string? BearerOf(HttpContext httpContext)
        {
            StringValues authorization = httpContext.Request.Headers.Authorization;
            if (authorization.Count != 1 || authorization[0] is not string value || !value.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string token = value[BearerPrefix.Length..].Trim();
            return token.Length == 0 ? null : token;
        }
    }
}
