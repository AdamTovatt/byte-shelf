using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Connections.Models;
using ByteShelf.Server.Shared.Errors;

namespace ByteShelf.Server.Connections.Services
{
    /// <summary>The signed-in user's connected apps: listing them and ending one.</summary>
    public sealed class ConnectionService
    {
        private readonly IConnectionRepository _connectionRepository;
        private readonly TimeProvider _timeProvider;

        public ConnectionService(IConnectionRepository connectionRepository, TimeProvider timeProvider)
        {
            _connectionRepository = connectionRepository;
            _timeProvider = timeProvider;
        }

        /// <summary>The user's connections that can still renew their tokens, newest first.</summary>
        public async Task<IReadOnlyList<ConnectedApp>> ListAsync(Guid userId)
        {
            IReadOnlyList<Connection> connections = await _connectionRepository.GetUsedForUserAsync(
                userId,
                // A connection last given tokens longer ago than this has no refresh token left that works.
                usedSince: _timeProvider.GetUtcNow() - ConnectionAuthorizationServer.RefreshTokenLifetime);
            return connections.Select(connection => new ConnectedApp
            {
                Id = connection.Id,
                Name = connection.ClientName,
                ClientId = connection.ClientId,
                ApprovedAt = connection.ApprovedAt,
                // Listed only once it got tokens, so it has been used.
                LastUsedAt = connection.LastUsedAt ?? throw new InvalidOperationException($"The connection {connection.Id:D} is listed but was never used."),
                Shelves = connection.Shelves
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
