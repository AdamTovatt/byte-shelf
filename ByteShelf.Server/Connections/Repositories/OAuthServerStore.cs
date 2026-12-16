using System.Data.Common;
using System.Text.Json;
using ByteShelf.Server.Access.Repositories;
using EasyReasy.Auth;
using EasyReasy.Database;
using EasyReasy.Database.Mapping;

namespace ByteShelf.Server.Connections.Repositories
{
    /// <summary>
    /// EasyReasy.Auth's authorization server's rows over SQLite: the <c>oauth_*</c> tables.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Each call is committed when it returns</b>, as the library requires: it orders separate calls (a
    /// code marked invalidated before its refresh tokens, a consumed token read again after its successor is
    /// stored), and that order is what keeps a redemption or a refresh racing a revocation from leaving a
    /// token alive. No call joins a caller's transaction. The three completions are atomic by their
    /// <c>WHERE ... IS NULL</c> and true for the first caller only.
    /// </para>
    /// <para>
    /// <b>Only hashes are kept</b>: request ids, codes, refresh tokens and client secrets reach this store as
    /// their SHA-256. A grant id is a connection's id, so a code and a refresh token name their connection
    /// and go with it. The rows are this server's own, never replicated.
    /// </para>
    /// <para>
    /// <b>A connection lives exactly as long as its tokens.</b> Each approval has one code and one refresh token
    /// family. Whatever the library invalidates of it (a code presented twice, a refresh token reused or
    /// revoked, a grant revoked) deletes the connection, so its access token stops at once and its user no
    /// longer sees it; no row is ever kept invalidated. Storing a refresh token marks the connection used then,
    /// so its last use is its newest refresh token's start: the sweep deletes one whose newest refresh token has
    /// expired, and one never given tokens once its code has. The connection's own rows are written through
    /// <see cref="IConnectionRepository"/>.
    /// </para>
    /// </remarks>
    public sealed class OAuthServerStore : RepositoryBase, IOAuthServerStore
    {
        /// <summary>
        /// Ends an insert of a code or refresh token, which stores it only while its connection exists. One ended
        /// (deleted) while the library was issuing it stores nothing, rather than failing on the reference, and the
        /// code or token is refused as unknown when it is used.
        /// </summary>
        private const string WhileTheConnectionLasts = "WHERE EXISTS (SELECT 1 FROM connection WHERE id = @ConnectionId)";

        private readonly IDbSessionFactory _sessionFactory;
        private readonly IConnectionRepository _connectionRepository;

        public OAuthServerStore(DbDataSource dataSource, IDbSessionFactory sessionFactory, IConnectionRepository connectionRepository)
            : base(dataSource, sessionFactory)
        {
            _sessionFactory = sessionFactory;
            _connectionRepository = connectionRepository;
        }

        /// <inheritdoc />
        public async Task StoreClientAsync(OAuthClient client, CancellationToken cancellationToken = default)
        {
            await ExecuteAsync(
                @"INSERT INTO oauth_client (client_id, client_secret_hash, authentication_method, redirect_uris, client_name, client_uri, created_at)
                  VALUES (@ClientId, @ClientSecretHash, @AuthenticationMethod, @RedirectUris, @ClientName, @ClientUri, @CreatedAt)",
                new
                {
                    client.ClientId,
                    client.ClientSecretHash,
                    AuthenticationMethod = OAuthClientAuthenticationMethodNames.ToName(client.AuthenticationMethod),
                    RedirectUris = JsonSerializer.Serialize(client.RedirectUris),
                    client.ClientName,
                    client.ClientUri,
                    client.CreatedAt,
                });
        }

        /// <inheritdoc />
        public async Task<OAuthClient?> GetClientAsync(string clientId, CancellationToken cancellationToken = default)
        {
            ClientEntity? entity = await QuerySingleAsync<ClientEntity>(
                $@"SELECT client_id AS {nameof(ClientEntity.ClientId)},
                          client_secret_hash AS {nameof(ClientEntity.ClientSecretHash)},
                          authentication_method AS {nameof(ClientEntity.AuthenticationMethod)},
                          redirect_uris AS {nameof(ClientEntity.RedirectUris)},
                          client_name AS {nameof(ClientEntity.ClientName)},
                          client_uri AS {nameof(ClientEntity.ClientUri)},
                          created_at AS {nameof(ClientEntity.CreatedAt)}
                   FROM oauth_client
                   WHERE client_id = @{nameof(clientId)}",
                new { clientId });
            return entity?.ToClient();
        }

        /// <inheritdoc />
        public async Task StoreAuthorizationRequestAsync(OAuthAuthorizationRequest request, CancellationToken cancellationToken = default)
        {
            await ExecuteAsync(
                @"INSERT INTO oauth_authorization_request (
                      request_hash, client_id, client_name, client_uri, redirect_uri, state, code_challenge, scope, resource, expires_at, completed_at)
                  VALUES (
                      @RequestHash, @ClientId, @ClientName, @ClientUri, @RedirectUri, @State, @CodeChallenge, @Scope, @Resource, @ExpiresAt, @CompletedAt)",
                request);
        }

        /// <inheritdoc />
        public async Task<OAuthAuthorizationRequest?> GetAuthorizationRequestAsync(string requestHash, CancellationToken cancellationToken = default)
        {
            RequestEntity? entity = await QuerySingleAsync<RequestEntity>(
                $@"SELECT request_hash AS {nameof(RequestEntity.RequestHash)},
                          client_id AS {nameof(RequestEntity.ClientId)},
                          client_name AS {nameof(RequestEntity.ClientName)},
                          client_uri AS {nameof(RequestEntity.ClientUri)},
                          redirect_uri AS {nameof(RequestEntity.RedirectUri)},
                          state,
                          code_challenge AS {nameof(RequestEntity.CodeChallenge)},
                          scope,
                          resource,
                          expires_at AS {nameof(RequestEntity.ExpiresAt)},
                          completed_at AS {nameof(RequestEntity.CompletedAt)}
                   FROM oauth_authorization_request
                   WHERE request_hash = @{nameof(requestHash)}",
                new { requestHash });
            return entity?.ToRequest();
        }

        /// <inheritdoc />
        public async Task<bool> CompleteAuthorizationRequestAsync(string requestHash, DateTime completedAt, CancellationToken cancellationToken = default)
        {
            return await ExecuteAsync(
                $@"UPDATE oauth_authorization_request SET completed_at = @{nameof(completedAt)}
                   WHERE request_hash = @{nameof(requestHash)} AND completed_at IS NULL",
                new { requestHash, completedAt }) == 1;
        }

        /// <inheritdoc />
        public async Task StoreAuthorizationCodeAsync(OAuthAuthorizationCode code, CancellationToken cancellationToken = default)
        {
            await ExecuteAsync(
                @"INSERT INTO oauth_authorization_code (
                      code_hash, client_id, redirect_uri, code_challenge, resource, connection_id, subject, auth_type,
                      serialized_claims, serialized_roles, family_id, expires_at, redeemed_at)
                  SELECT
                      @CodeHash, @ClientId, @RedirectUri, @CodeChallenge, @Resource, @ConnectionId, @Subject, @AuthType,
                      @SerializedClaims, @SerializedRoles, @FamilyId, @ExpiresAt, @RedeemedAt
                  " + WhileTheConnectionLasts,
                new
                {
                    code.CodeHash,
                    code.ClientId,
                    code.RedirectUri,
                    code.CodeChallenge,
                    code.Resource,
                    ConnectionId = ConnectionIdOf(code.GrantId),
                    code.Subject,
                    code.AuthType,
                    code.SerializedClaims,
                    code.SerializedRoles,
                    code.FamilyId,
                    code.ExpiresAt,
                    code.RedeemedAt,
                });
        }

        /// <inheritdoc />
        public async Task<OAuthAuthorizationCode?> GetAuthorizationCodeAsync(string codeHash, CancellationToken cancellationToken = default)
        {
            CodeEntity? entity = await QuerySingleAsync<CodeEntity>(
                $@"SELECT code_hash AS {nameof(CodeEntity.CodeHash)},
                          client_id AS {nameof(CodeEntity.ClientId)},
                          redirect_uri AS {nameof(CodeEntity.RedirectUri)},
                          code_challenge AS {nameof(CodeEntity.CodeChallenge)},
                          resource,
                          connection_id AS {nameof(CodeEntity.ConnectionId)},
                          subject,
                          auth_type AS {nameof(CodeEntity.AuthType)},
                          serialized_claims AS {nameof(CodeEntity.SerializedClaims)},
                          serialized_roles AS {nameof(CodeEntity.SerializedRoles)},
                          family_id AS {nameof(CodeEntity.FamilyId)},
                          expires_at AS {nameof(CodeEntity.ExpiresAt)},
                          redeemed_at AS {nameof(CodeEntity.RedeemedAt)}
                   FROM oauth_authorization_code
                   WHERE code_hash = @{nameof(codeHash)}",
                new { codeHash });
            return entity?.ToCode();
        }

        /// <inheritdoc />
        public async Task<bool> RedeemAuthorizationCodeAsync(string codeHash, DateTime redeemedAt, CancellationToken cancellationToken = default)
        {
            return await ExecuteAsync(
                $"UPDATE oauth_authorization_code SET redeemed_at = @{nameof(redeemedAt)} WHERE code_hash = @{nameof(codeHash)} AND redeemed_at IS NULL",
                new { codeHash, redeemedAt }) == 1;
        }

        /// <inheritdoc />
        /// <remarks>Marks the connection used as the token is stored, in one transaction.</remarks>
        public async Task StoreRefreshTokenAsync(OAuthRefreshToken refreshToken, CancellationToken cancellationToken = default)
        {
            Guid connectionId = ConnectionIdOf(refreshToken.GrantId);
            await using IDbTransactionSession session = await _sessionFactory.CreateSessionWithTransactionAsync();
            int stored = await session.Connection.ExecuteAsync(
                @"INSERT INTO oauth_refresh_token (
                      token_hash, family_id, connection_id, client_id, subject, auth_type, serialized_claims, serialized_roles,
                      created_at, expires_at, consumed_at)
                  SELECT
                      @TokenHash, @FamilyId, @ConnectionId, @ClientId, @Subject, @AuthType, @SerializedClaims, @SerializedRoles,
                      @CreatedAt, @ExpiresAt, @ConsumedAt
                  " + WhileTheConnectionLasts,
                new
                {
                    refreshToken.TokenHash,
                    refreshToken.FamilyId,
                    ConnectionId = connectionId,
                    refreshToken.ClientId,
                    refreshToken.Subject,
                    refreshToken.AuthType,
                    refreshToken.SerializedClaims,
                    refreshToken.SerializedRoles,
                    refreshToken.CreatedAt,
                    refreshToken.ExpiresAt,
                    refreshToken.ConsumedAt,
                },
                transaction: session.Transaction);
            if (stored == 1)
            {
                await _connectionRepository.MarkUsedAsync(connectionId, AsUtc(refreshToken.CreatedAt), session);
            }

            await session.CommitAsync();
        }

        /// <inheritdoc />
        public async Task<OAuthRefreshToken?> GetRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken = default)
        {
            RefreshTokenEntity? entity = await QuerySingleAsync<RefreshTokenEntity>(
                $@"SELECT token_hash AS {nameof(RefreshTokenEntity.TokenHash)},
                          family_id AS {nameof(RefreshTokenEntity.FamilyId)},
                          connection_id AS {nameof(RefreshTokenEntity.ConnectionId)},
                          client_id AS {nameof(RefreshTokenEntity.ClientId)},
                          subject,
                          auth_type AS {nameof(RefreshTokenEntity.AuthType)},
                          serialized_claims AS {nameof(RefreshTokenEntity.SerializedClaims)},
                          serialized_roles AS {nameof(RefreshTokenEntity.SerializedRoles)},
                          created_at AS {nameof(RefreshTokenEntity.CreatedAt)},
                          expires_at AS {nameof(RefreshTokenEntity.ExpiresAt)},
                          consumed_at AS {nameof(RefreshTokenEntity.ConsumedAt)}
                   FROM oauth_refresh_token
                   WHERE token_hash = @{nameof(tokenHash)}",
                new { tokenHash });
            return entity?.ToRefreshToken();
        }

        /// <inheritdoc />
        public async Task<bool> ConsumeRefreshTokenAsync(string tokenHash, DateTime consumedAt, CancellationToken cancellationToken = default)
        {
            return await ExecuteAsync(
                $"UPDATE oauth_refresh_token SET consumed_at = @{nameof(consumedAt)} WHERE token_hash = @{nameof(tokenHash)} AND consumed_at IS NULL",
                new { tokenHash, consumedAt }) == 1;
        }

        /// <inheritdoc />
        /// <remarks>Deletes the family's connection.</remarks>
        public async Task InvalidateRefreshTokenFamilyAsync(string familyId, CancellationToken cancellationToken = default)
        {
            await DeleteConnectionOfAsync($"SELECT connection_id FROM oauth_refresh_token WHERE family_id = @{nameof(familyId)} LIMIT 1", new { familyId });
        }

        /// <inheritdoc />
        /// <remarks>Deletes the code's connection.</remarks>
        public async Task InvalidateAuthorizationCodeAsync(string codeHash, CancellationToken cancellationToken = default)
        {
            await DeleteConnectionOfAsync($"SELECT connection_id FROM oauth_authorization_code WHERE code_hash = @{nameof(codeHash)}", new { codeHash });
        }

        /// <inheritdoc />
        /// <remarks>Deletes the grant's connection.</remarks>
        public async Task InvalidateGrantAuthorizationCodesAsync(string grantId, CancellationToken cancellationToken = default)
        {
            await _connectionRepository.DeleteAsync(ConnectionIdOf(grantId));
        }

        /// <inheritdoc />
        /// <remarks>Deletes the grant's connection.</remarks>
        public async Task InvalidateGrantRefreshTokensAsync(string grantId, CancellationToken cancellationToken = default)
        {
            await _connectionRepository.DeleteAsync(ConnectionIdOf(grantId));
        }

        /// <inheritdoc />
        public async Task DeleteExpiredAsync(DateTime now, DateTime clientsRegisteredBefore, CancellationToken cancellationToken = default)
        {
            // One transaction, so the clients' test reads the rows as the deletions before it leave them, the lapsed
            // connections' cascades included: a client is kept while any row of it is left, a pending authorization
            // or an unredeemed code as well as a refresh token.
            await using IDbTransactionSession session = await _sessionFactory.CreateSessionWithTransactionAsync();
            await session.Connection.ExecuteAsync(
                $@"DELETE FROM oauth_authorization_request WHERE expires_at <= @{nameof(now)};
                   DELETE FROM oauth_authorization_code WHERE expires_at <= @{nameof(now)};
                   DELETE FROM oauth_refresh_token WHERE expires_at <= @{nameof(now)};",
                new { now },
                transaction: session.Transaction);
            DateTimeOffset at = AsUtc(now);
            await _connectionRepository.DeleteLapsedAsync(
                usedBefore: at - ConnectionAuthorizationServer.RefreshTokenLifetime,
                approvedBefore: at - ConnectionAuthorizationServer.AuthorizationCodeLifetime,
                session);
            await session.Connection.ExecuteAsync(
                $@"DELETE FROM oauth_client
                   WHERE created_at < @{nameof(clientsRegisteredBefore)}
                     AND NOT EXISTS (SELECT 1 FROM oauth_authorization_request r WHERE r.client_id = oauth_client.client_id)
                     AND NOT EXISTS (SELECT 1 FROM oauth_authorization_code c WHERE c.client_id = oauth_client.client_id)
                     AND NOT EXISTS (SELECT 1 FROM oauth_refresh_token t WHERE t.client_id = oauth_client.client_id);",
                new { clientsRegisteredBefore },
                transaction: session.Transaction);
            await session.CommitAsync();
        }

        /// <summary>Deletes the connection <paramref name="findConnectionId"/> finds in this store's rows; nothing when it finds none.</summary>
        private async Task DeleteConnectionOfAsync(string findConnectionId, object parameters)
        {
            await using IDbTransactionSession session = await _sessionFactory.CreateSessionWithTransactionAsync();
            Guid? connectionId = await session.Connection.QuerySingleOrDefaultAsync<Guid?>(findConnectionId, parameters, transaction: session.Transaction);
            if (connectionId != null)
            {
                await _connectionRepository.DeleteAsync(connectionId.Value, session);
            }

            await session.CommitAsync();
        }

        /// <summary>The library's times are UTC, whatever their kind says.</summary>
        private static DateTimeOffset AsUtc(DateTime time)
        {
            return new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc));
        }

        private async Task<int> ExecuteAsync(string query, object parameters)
        {
            return await UseSessionAsync(async (dbSession) =>
                await dbSession.Connection.ExecuteAsync(query, parameters, transaction: dbSession.Transaction));
        }

        private async Task<T?> QuerySingleAsync<T>(string query, object parameters)
            where T : class
        {
            return await UseSessionAsync(async (dbSession) =>
                await dbSession.Connection.QuerySingleOrDefaultAsync<T>(query, parameters, transaction: dbSession.Transaction));
        }

        // A grant id is a connection's id, which ConnectionGrantHandler alone chooses; anything else is a
        // programming error, not a request to refuse.
        private static Guid ConnectionIdOf(string grantId)
        {
            return Guid.TryParse(grantId, out Guid connectionId)
                ? connectionId
                : throw new ArgumentException($"A grant id names a connection; '{grantId}' does not.", nameof(grantId));
        }

        private sealed class ClientEntity
        {
            public string ClientId { get; set; } = string.Empty;
            public string? ClientSecretHash { get; set; }
            public string AuthenticationMethod { get; set; } = string.Empty;
            public string RedirectUris { get; set; } = string.Empty;
            public string? ClientName { get; set; }
            public string? ClientUri { get; set; }
            public DateTime CreatedAt { get; set; }

            public OAuthClient ToClient()
            {
                return new OAuthClient
                {
                    ClientId = ClientId,
                    ClientSecretHash = ClientSecretHash,
                    AuthenticationMethod = OAuthClientAuthenticationMethodNames.TryParse(AuthenticationMethod, out OAuthClientAuthenticationMethod method)
                        ? method
                        : throw new InvalidOperationException($"'{AuthenticationMethod}' is not a stored client authentication method."),
                    RedirectUris = JsonSerializer.Deserialize<List<string>>(RedirectUris) ?? [],
                    ClientName = ClientName,
                    ClientUri = ClientUri,
                    CreatedAt = CreatedAt,
                };
            }
        }

        private sealed class RequestEntity
        {
            public string RequestHash { get; set; } = string.Empty;
            public string ClientId { get; set; } = string.Empty;
            public string? ClientName { get; set; }
            public string? ClientUri { get; set; }
            public string RedirectUri { get; set; } = string.Empty;
            public string? State { get; set; }
            public string CodeChallenge { get; set; } = string.Empty;
            public string? Scope { get; set; }
            public string? Resource { get; set; }
            public DateTime ExpiresAt { get; set; }
            public DateTime? CompletedAt { get; set; }

            public OAuthAuthorizationRequest ToRequest()
            {
                return new OAuthAuthorizationRequest
                {
                    RequestHash = RequestHash,
                    ClientId = ClientId,
                    ClientName = ClientName,
                    ClientUri = ClientUri,
                    RedirectUri = RedirectUri,
                    State = State,
                    CodeChallenge = CodeChallenge,
                    Scope = Scope,
                    Resource = Resource,
                    ExpiresAt = ExpiresAt,
                    CompletedAt = CompletedAt,
                };
            }
        }

        private sealed class CodeEntity
        {
            public string CodeHash { get; set; } = string.Empty;
            public string ClientId { get; set; } = string.Empty;
            public string RedirectUri { get; set; } = string.Empty;
            public string CodeChallenge { get; set; } = string.Empty;
            public string? Resource { get; set; }
            public Guid ConnectionId { get; set; }
            public string Subject { get; set; } = string.Empty;
            public string AuthType { get; set; } = string.Empty;
            public string? SerializedClaims { get; set; }
            public string? SerializedRoles { get; set; }
            public string FamilyId { get; set; } = string.Empty;
            public DateTime ExpiresAt { get; set; }
            public DateTime? RedeemedAt { get; set; }

            public OAuthAuthorizationCode ToCode()
            {
                return new OAuthAuthorizationCode
                {
                    CodeHash = CodeHash,
                    ClientId = ClientId,
                    RedirectUri = RedirectUri,
                    CodeChallenge = CodeChallenge,
                    Resource = Resource,
                    GrantId = ConnectionId.ToString(),
                    Subject = Subject,
                    AuthType = AuthType,
                    SerializedClaims = SerializedClaims,
                    SerializedRoles = SerializedRoles,
                    FamilyId = FamilyId,
                    ExpiresAt = ExpiresAt,
                    RedeemedAt = RedeemedAt,
                };
            }
        }

        private sealed class RefreshTokenEntity
        {
            public string TokenHash { get; set; } = string.Empty;
            public string FamilyId { get; set; } = string.Empty;
            public Guid ConnectionId { get; set; }
            public string ClientId { get; set; } = string.Empty;
            public string Subject { get; set; } = string.Empty;
            public string AuthType { get; set; } = string.Empty;
            public string? SerializedClaims { get; set; }
            public string? SerializedRoles { get; set; }
            public DateTime CreatedAt { get; set; }
            public DateTime ExpiresAt { get; set; }
            public DateTime? ConsumedAt { get; set; }

            public OAuthRefreshToken ToRefreshToken()
            {
                return new OAuthRefreshToken
                {
                    TokenHash = TokenHash,
                    FamilyId = FamilyId,
                    GrantId = ConnectionId.ToString(),
                    ClientId = ClientId,
                    Subject = Subject,
                    AuthType = AuthType,
                    SerializedClaims = SerializedClaims,
                    SerializedRoles = SerializedRoles,
                    CreatedAt = CreatedAt,
                    ExpiresAt = ExpiresAt,
                    ConsumedAt = ConsumedAt,
                };
            }
        }
    }
}
