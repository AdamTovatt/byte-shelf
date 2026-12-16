using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Connections.Models;
using ByteShelf.Server.Links.Repositories;
using ByteShelf.Server.Shared.Errors;
using EasyReasy.Auth;
using EasyReasy.Database;

namespace ByteShelf.Server.Connections.Services
{
    /// <summary>The signed-in user's connected apps: listing them and ending one.</summary>
    public sealed class ConnectionService
    {
        private readonly IDbSessionFactory _sessionFactory;
        private readonly IConnectionRepository _connectionRepository;
        private readonly ILinkRepository _linkRepository;
        private readonly TimeProvider _timeProvider;
        private readonly IOAuthGrantService? _grantService;

        public ConnectionService(
            IDbSessionFactory sessionFactory,
            IConnectionRepository connectionRepository,
            ILinkRepository linkRepository,
            TimeProvider timeProvider,
            // None while connecting is off here (ConnectionsAvailability): then no connection's token is accepted at all.
            IOAuthGrantService? grantService = null)
        {
            _sessionFactory = sessionFactory;
            _connectionRepository = connectionRepository;
            _linkRepository = linkRepository;
            _grantService = grantService;
            _timeProvider = timeProvider;
        }

        /// <summary>The user's connections that work, newest first.</summary>
        public async Task<IReadOnlyList<ConnectedApp>> ListAsync(Guid userId)
        {
            IReadOnlyList<Connection> connections = await _connectionRepository.GetLiveForUserAsync(userId);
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
        /// Ends the user's connection: its access token is refused from the next request on, since every
        /// request reads the connection, its refresh tokens are invalidated, and the links it made are
        /// removed. A deleted key's or user's links go with its row; an ended connection keeps its row, so
        /// its links are removed with the ending. 404 when the user has no such connection that works.
        /// </summary>
        public async Task EndAsync(Guid userId, Guid connectionId)
        {
            await using (IDbTransactionSession session = await _sessionFactory.CreateSessionWithTransactionAsync())
            {
                if (!await _connectionRepository.EndAsync(connectionId, userId, _timeProvider.GetUtcNow(), session))
                {
                    throw new NotFoundException("You have no such connected app.");
                }

                await _linkRepository.DeleteMadeByAsync(new ShelfCallerReference(ShelfCallerKind.Connection, connectionId), session);
                await session.CommitAsync();
            }

            // Ended first, so a failure here leaves refreshes denied anyway: the grant handler reads the connection.
            if (_grantService != null)
            {
                await _grantService.RevokeGrantAsync(connectionId.ToString());
            }
        }
    }
}
