using System.Security.Claims;
using System.Text.Json;
using ByteShelf.Server.Access.Auth;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Access.Services;
using ByteShelf.Server.Connections.Models;
using ByteShelf.Server.Shared.Auth;
using ByteShelf.Server.Shared.Json;
using ByteShelf.Server.Users.Models;
using ByteShelf.Server.Users.Repositories;
using ByteShelf.Server.Users.Services;
using ByteShelfCommon;
using EasyReasy.Auth;
using EasyReasy.Database;

namespace ByteShelf.Server.Connections.Services
{
    /// <summary>
    /// Decides the authorization server's two questions: whether the signed-in user may connect an app to
    /// the shelves they picked on the consent page, and, on every refresh, whether the connection still works.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Approval</b> takes at least one shelf, each one the user reaches at that moment, with a ceiling: the
    /// most the app may do there. The connection is recorded under the authorization request, so two
    /// approvals of the same request at once (a double submit) name one connection, and only to the user
    /// who made it; once the library completes the request, it refuses any later approval itself. A new request is a new connection, even from an app
    /// the user connected before: one user may connect the same app from two machines.
    /// </para>
    /// <para>
    /// <b>The tokens carry the connection</b> (<see cref="ProgramCallerAuthentication.ConnectionIdClaim"/>) and
    /// no role: what the connection may do is read from its row on every request
    /// (<see cref="ProgramCallerAuthenticationHandler"/>), never from the token. <b>Every refresh reads the
    /// connection again</b> and is denied once its user is gone, or the token's user or app is not the
    /// connection's. Ending a connection deletes its refresh tokens, so the library refuses those as unknown
    /// before asking.
    /// </para>
    /// </remarks>
    public sealed class ConnectionGrantHandler : IOAuthGrantHandler
    {
        /// <summary>The auth type a connection's tokens carry.</summary>
        public const string AuthType = "connection";

        private readonly IDbSessionFactory _sessionFactory;
        private readonly IConnectionRepository _connectionRepository;
        private readonly IUserLoginRepository _loginRepository;
        private readonly IShelfAccessResolver _accessResolver;
        private readonly ShelfCallers _callers;
        private readonly TimeProvider _timeProvider;

        public ConnectionGrantHandler(
            IDbSessionFactory sessionFactory,
            IConnectionRepository connectionRepository,
            IUserLoginRepository loginRepository,
            IShelfAccessResolver accessResolver,
            ShelfCallers callers,
            TimeProvider timeProvider)
        {
            _sessionFactory = sessionFactory;
            _connectionRepository = connectionRepository;
            _loginRepository = loginRepository;
            _accessResolver = accessResolver;
            _callers = callers;
            _timeProvider = timeProvider;
        }

        /// <inheritdoc />
        public async Task<OAuthApprovalDecision> ApproveAsync(OAuthApprovalContext context, CancellationToken cancellationToken)
        {
            IReadOnlyList<ConnectionShelfChoice>? choices = ReadChoices(context.ApprovalBody);
            if (choices == null || choices.Count == 0)
            {
                return OAuthApprovalDecision.Refuse("Pick at least one shelf for the app to reach.");
            }

            if (choices.Select(choice => choice.ShelfId).Distinct().Count() != choices.Count)
            {
                return OAuthApprovalDecision.Refuse("Pick each shelf once.");
            }

            if (choices.Any(choice => !Enum.IsDefined(choice.Permission)))
            {
                return OAuthApprovalDecision.Refuse("Pick read, add only or read and write for each shelf.");
            }

            Guid userId = context.HttpContext.GetUserGuid();
            UserCredentials? credentials = await _loginRepository.GetCredentialsByUserIdAsync(userId);
            if (credentials == null)
            {
                return OAuthApprovalDecision.Refuse("Your account no longer exists.");
            }

            // The connection is stamped with the password the approving session was signed in with, so a session
            // that predates a password change cannot approve one that outlives it.
            string? credentialStamp = CredentialStamp.StampOf(context.HttpContext.User.Claims);
            if (!CredentialStamp.Matches(credentialStamp, credentials.PasswordHash))
            {
                return OAuthApprovalDecision.Refuse("Your password has changed since you signed in. Sign in again.");
            }

            User user = credentials.User;

            Dictionary<Guid, string> reached = (await _accessResolver.GetAccessesAsync(ShelfCaller.ForUser(user))).ToDictionary(access => access.Shelf.Id, access => access.Shelf.Name);
            if (choices.Any(choice => !reached.ContainsKey(choice.ShelfId)))
            {
                return OAuthApprovalDecision.Refuse("You can no longer reach one of the shelves you picked. Load the page again and pick again.");
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            Connection approved = new Connection
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                ClientId = context.Client.ClientId,
                ClientName = NameOf(context.Client),
                ApprovedAt = now,
                CredentialStamp = credentialStamp!,
                Shelves = choices.Select(choice => new ConnectionShelf(choice.ShelfId, reached[choice.ShelfId], choice.Permission)).ToList(),
            };

            Connection connection = await RecordAsync(approved, SecureToken.Hash(context.RequestId));
            if (connection.UserId != user.Id)
            {
                return OAuthApprovalDecision.Refuse("Someone else approved this request.");
            }

            return OAuthApprovalDecision.Approve(new OAuthGrant
            {
                GrantId = connection.Id.ToString(),
                Subject = connection.UserId.ToString(),
                AuthType = AuthType,
                Claims = ClaimsOf(connection),
                Roles = [],
            });
        }

        /// <inheritdoc />
        public async Task<RefreshClaimsDecision> RefreshAsync(OAuthRefreshContext context, CancellationToken cancellationToken)
        {
            ConnectionCaller? caller = await _callers.ForConnectionTokenAsync(context.GrantId, context.Subject, context.ClientId);
            return caller == null ? RefreshClaimsDecision.Deny() : RefreshClaimsDecision.Allow(ClaimsOf(caller.Connection), []);
        }

        /// <summary>
        /// Stores the connection under the request, or answers the one an approval of the same request at once
        /// stored first. The library completes a request on its first approval and refuses any later one, so
        /// the one found here was stored moments ago and has not been ended since.
        /// </summary>
        private async Task<Connection> RecordAsync(Connection connection, string requestHash)
        {
            await using IDbTransactionSession session = await _sessionFactory.CreateSessionWithTransactionAsync();
            Connection recorded = await _connectionRepository.InsertAsync(connection, requestHash, session)
                ? connection
                : await _connectionRepository.GetByRequestAsync(requestHash, session)
                    ?? throw new InvalidOperationException("A connection was recorded under this request, and is gone.");
            await session.CommitAsync();
            return recorded;
        }

        private static IReadOnlyList<Claim> ClaimsOf(Connection connection)
        {
            return [new Claim(ProgramCallerAuthentication.ConnectionIdClaim, connection.Id.ToString())];
        }

        // The body is the consent page's, posted to the library's endpoint and handed here unread: anything that
        // does not read as one is no choice at all.
        private static IReadOnlyList<ConnectionShelfChoice>? ReadChoices(JsonElement? body)
        {
            if (body is not JsonElement element || element.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            try
            {
                return element.Deserialize<ConnectionApproval>(JsonDefaults.RequestBody)?.Shelves;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        // The client's own name, which it chose, kept beside the user who approved it; one that gave none is
        // named by where its metadata document was fetched from, or else by its id.
        private static string NameOf(OAuthClientInfo client)
        {
            if (!string.IsNullOrWhiteSpace(client.ClientName))
            {
                return client.ClientName.Trim();
            }

            return !string.IsNullOrWhiteSpace(client.MetadataDocumentHost) ? client.MetadataDocumentHost : client.ClientId;
        }
    }
}
