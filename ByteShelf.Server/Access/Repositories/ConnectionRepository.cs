using System.Data.Common;
using ByteShelf.Server.Access.Models;
using EasyReasy.Database;
using EasyReasy.Database.Mapping;

namespace ByteShelf.Server.Access.Repositories
{
    /// <inheritdoc cref="IConnectionRepository"/>
    public class ConnectionRepository : RepositoryBase, IConnectionRepository
    {
        private const string SelectColumns = $@"
            c.id,
            c.user_id AS {nameof(ConnectionEntity.UserId)},
            c.client_id AS {nameof(ConnectionEntity.ClientId)},
            c.client_name AS {nameof(ConnectionEntity.ClientName)},
            c.approved_at AS {nameof(ConnectionEntity.ApprovedAt)},
            c.credential_stamp AS {nameof(ConnectionEntity.CredentialStamp)},
            c.last_used_at AS {nameof(ConnectionEntity.LastUsedAt)}";

        public ConnectionRepository(DbDataSource dataSource, IDbSessionFactory sessionFactory)
            : base(dataSource, sessionFactory)
        {
        }

        /// <inheritdoc />
        public async Task<Connection?> GetAsync(Guid id, IDbSession? session = null)
        {
            return (await GetWhereAsync($"c.id = @{nameof(id)}", new { id }, session)).SingleOrDefault();
        }

        /// <inheritdoc />
        public async Task<Connection?> GetByRequestAsync(string requestHash, IDbSession? session = null)
        {
            return (await GetWhereAsync($"c.request_hash = @{nameof(requestHash)}", new { requestHash }, session)).SingleOrDefault();
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<UsedConnection>> GetUsedForUserAsync(Guid userId, string credentialStamp, DateTimeOffset usedSince, IDbSession? session = null)
        {
            IReadOnlyList<Connection> connections = await GetWhereAsync(
                $"c.user_id = @{nameof(userId)} AND c.credential_stamp = @{nameof(credentialStamp)} AND c.last_used_at >= @{nameof(usedSince)}",
                new { userId, credentialStamp, usedSince },
                session);

            // The query picks only rows with a last use.
            return connections.Select(connection => new UsedConnection(connection, connection.LastUsedAt!.Value)).ToList();
        }

        /// <summary>The connections <paramref name="where"/> picks, newest first, each with its shelves by name, in two statements.</summary>
        private async Task<IReadOnlyList<Connection>> GetWhereAsync(string where, object parameters, IDbSession? session)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string connectionsQuery = $"SELECT {SelectColumns} FROM connection c WHERE {where} ORDER BY c.approved_at DESC, c.id";
                List<ConnectionEntity> connections = (await dbSession.Connection.QueryAsync<ConnectionEntity>(
                    connectionsQuery, parameters, transaction: dbSession.Transaction)).ToList();
                if (connections.Count == 0)
                {
                    return (IReadOnlyList<Connection>)Array.Empty<Connection>();
                }

                string shelvesQuery = $@"
                    SELECT
                        cs.connection_id AS {nameof(ConnectionShelfEntity.ConnectionId)},
                        cs.shelf_id AS {nameof(ConnectionShelfEntity.ShelfId)},
                        s.name AS {nameof(ConnectionShelfEntity.ShelfName)},
                        cs.permission
                    FROM connection_shelf cs
                    JOIN connection c ON c.id = cs.connection_id
                    JOIN shelf s ON s.id = cs.shelf_id
                    WHERE {where}
                    ORDER BY s.name";
                ILookup<Guid, ConnectionShelf> shelves = (await dbSession.Connection.QueryAsync<ConnectionShelfEntity>(
                    shelvesQuery, parameters, transaction: dbSession.Transaction))
                    .ToLookup(shelf => shelf.ConnectionId, shelf => shelf.ToDomain());

                return (IReadOnlyList<Connection>)connections.Select(connection => connection.ToDomain(shelves[connection.Id].ToList())).ToList();
            }, session);
        }

        /// <inheritdoc />
        public async Task<bool> InsertAsync(Connection connection, string requestHash, IDbSession session)
        {
            string insertConnection = @"
                INSERT INTO connection (id, user_id, request_hash, client_id, client_name, approved_at, credential_stamp, last_used_at)
                VALUES (@Id, @UserId, @RequestHash, @ClientId, @ClientName, @ApprovedAt, @CredentialStamp, @LastUsedAt)
                ON CONFLICT (request_hash) DO NOTHING";

            int inserted = await session.Connection.ExecuteAsync(
                insertConnection,
                new
                {
                    connection.Id,
                    connection.UserId,
                    RequestHash = requestHash,
                    connection.ClientId,
                    connection.ClientName,
                    connection.ApprovedAt,
                    connection.CredentialStamp,
                    connection.LastUsedAt,
                },
                transaction: session.Transaction);
            if (inserted == 0)
            {
                return false;
            }

            string insertShelf = "INSERT INTO connection_shelf (connection_id, shelf_id, permission) VALUES (@ConnectionId, @ShelfId, @Permission)";
            foreach (ConnectionShelf shelf in connection.Shelves)
            {
                await session.Connection.ExecuteAsync(
                    insertShelf,
                    new { ConnectionId = connection.Id, shelf.ShelfId, Permission = PermissionColumns.ToColumn(shelf.Permission) },
                    transaction: session.Transaction);
            }

            return true;
        }

        /// <inheritdoc />
        public async Task<bool> DeleteAsync(Guid id, Guid userId, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $"DELETE FROM connection WHERE id = @{nameof(id)} AND user_id = @{nameof(userId)}";

                return await dbSession.Connection.ExecuteAsync(query, new { id, userId }, transaction: dbSession.Transaction) == 1;
            }, session);
        }

        /// <inheritdoc />
        public async Task DeleteAsync(Guid id, IDbSession? session = null)
        {
            await UseSessionAsync(async (dbSession) =>
                await dbSession.Connection.ExecuteAsync($"DELETE FROM connection WHERE id = @{nameof(id)}", new { id }, transaction: dbSession.Transaction), session);
        }

        /// <inheritdoc />
        public async Task MarkUsedAsync(Guid id, DateTimeOffset at, IDbSession session)
        {
            await session.Connection.ExecuteAsync(
                $"UPDATE connection SET last_used_at = @{nameof(at)} WHERE id = @{nameof(id)}",
                new { id, at },
                transaction: session.Transaction);
        }

        /// <inheritdoc />
        public async Task DeleteLapsedAsync(DateTimeOffset usedBefore, DateTimeOffset approvedBefore, IDbSession session)
        {
            await session.Connection.ExecuteAsync(
                $@"DELETE FROM connection WHERE last_used_at <= @{nameof(usedBefore)};
                   DELETE FROM connection WHERE last_used_at IS NULL AND approved_at < @{nameof(approvedBefore)};",
                new { usedBefore, approvedBefore },
                transaction: session.Transaction);
        }

        internal class ConnectionEntity
        {
            public Guid Id { get; set; }
            public Guid UserId { get; set; }
            public string ClientId { get; set; } = string.Empty;
            public string ClientName { get; set; } = string.Empty;
            public DateTimeOffset ApprovedAt { get; set; }
            public string CredentialStamp { get; set; } = string.Empty;
            public DateTimeOffset? LastUsedAt { get; set; }

            public Connection ToDomain(IReadOnlyList<ConnectionShelf> shelves)
            {
                return new Connection
                {
                    Id = Id,
                    UserId = UserId,
                    ClientId = ClientId,
                    ClientName = ClientName,
                    ApprovedAt = ApprovedAt,
                    CredentialStamp = CredentialStamp,
                    LastUsedAt = LastUsedAt,
                    Shelves = shelves,
                };
            }
        }

        internal class ConnectionShelfEntity
        {
            public Guid ConnectionId { get; set; }
            public Guid ShelfId { get; set; }
            public string ShelfName { get; set; } = string.Empty;
            public string Permission { get; set; } = string.Empty;

            public ConnectionShelf ToDomain()
            {
                return new ConnectionShelf(ShelfId, ShelfName, PermissionColumns.ToKeyPermission(Permission));
            }
        }
    }
}
