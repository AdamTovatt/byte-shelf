using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Connections.Models;
using ByteShelf.Server.Shared.Errors;
using ByteShelf.Server.Users.Models;
using ByteShelf.Server.Users.Repositories;
using ByteShelf.Server.Users.Services;

namespace ByteShelf.Server.Connections.Services
{
    /// <summary>The signed-in user's connected apps: listing them and ending one.</summary>
    public sealed class ConnectionService
    {
        private readonly IConnectionRepository _connectionRepository;
        private readonly IUserLoginRepository _loginRepository;
        private readonly TimeProvider _timeProvider;

        public ConnectionService(IConnectionRepository connectionRepository, IUserLoginRepository loginRepository, TimeProvider timeProvider)
        {
            _connectionRepository = connectionRepository;
            _loginRepository = loginRepository;
            _timeProvider = timeProvider;
        }

        /// <summary>The user's connections that still work and can renew their tokens, newest first.</summary>
        public async Task<IReadOnlyList<ConnectedApp>> ListAsync(Guid userId)
        {
            UserCredentials? credentials = await _loginRepository.GetCredentialsByUserIdAsync(userId);
            if (credentials == null)
            {
                return [];
            }

            IReadOnlyList<UsedConnection> connections = await _connectionRepository.GetUsedForUserAsync(
                userId,
                CredentialStamp.Of(credentials.PasswordHash),
                // A connection last given tokens longer ago than this has no refresh token left that works.
                usedSince: _timeProvider.GetUtcNow() - ConnectionAuthorizationServer.RefreshTokenLifetime);
            return connections.Select(used => new ConnectedApp
            {
                Id = used.Connection.Id,
                Name = used.Connection.ClientName,
                ClientId = used.Connection.ClientId,
                ApprovedAt = used.Connection.ApprovedAt,
                LastUsedAt = used.LastUsedAt,
                Shelves = used.Connection.Shelves
                    .Select(shelf => new ConnectedAppShelf { Shelf = shelf.ShelfName, Permission = shelf.Permission })
                    .ToList(),
            }).ToList();
        }

        /// <summary>
        /// Ends the user's connection by deleting it, as deleting a key does: its codes, refresh tokens and the
        /// links it made go with its row, and its access token is refused from the next request on, since every
        /// request reads the connection. 404 when the user has no such connection.
        /// </summary>
        public async Task EndAsync(Guid userId, Guid connectionId)
        {
            if (!await _connectionRepository.DeleteAsync(connectionId, userId))
            {
                throw new NotFoundException("You have no such connected app.");
            }
        }
    }
}
