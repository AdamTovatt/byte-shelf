using System.Data.Common;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Links.Models;
using EasyReasy.Database;
using EasyReasy.Database.Mapping;

namespace ByteShelf.Server.Links.Repositories
{
    public class LinkRepository : RepositoryBase, ILinkRepository
    {
        private const string SelectColumns = $@"
            link.id,
            link.shelf_id AS {nameof(LinkEntity.ShelfId)},
            link.kind,
            link.opens,
            link.file_id AS {nameof(LinkEntity.FileId)},
            link.directory_id AS {nameof(LinkEntity.DirectoryId)},
            link.path,
            link.overwrite,
            link.description,
            link.created_by_user_id AS {nameof(LinkEntity.CreatedByUserId)},
            link.created_by_key_id AS {nameof(LinkEntity.CreatedByKeyId)},
            link.created_by_connection_id AS {nameof(LinkEntity.CreatedByConnectionId)},
            link.created_at AS {nameof(LinkEntity.CreatedAt)},
            link.expires_at AS {nameof(LinkEntity.ExpiresAt)}";

        // Matches every row when all are null, else the rows of the one maker given: a row names exactly
        // one. Unqualified, for the DELETE too; no table it is joined with has these columns.
        private const string MadeByFilter = $@"
            (@{nameof(MakerFilter.MakerUserId)} IS NULL OR created_by_user_id = @{nameof(MakerFilter.MakerUserId)})
            AND (@{nameof(MakerFilter.MakerKeyId)} IS NULL OR created_by_key_id = @{nameof(MakerFilter.MakerKeyId)})
            AND (@{nameof(MakerFilter.MakerConnectionId)} IS NULL OR created_by_connection_id = @{nameof(MakerFilter.MakerConnectionId)})";

        public LinkRepository(DbDataSource dataSource, IDbSessionFactory sessionFactory)
            : base(dataSource, sessionFactory)
        {
        }

        /// <inheritdoc />
        public async Task InsertAsync(StoredLink link, byte[] codeHash, IDbSession? session = null)
        {
            LinkEntity entity = LinkEntity.From(link, codeHash);
            await UseSessionAsync(async (dbSession) =>
            {
                string query = @"
                    INSERT INTO shelf_link (id, shelf_id, kind, code_hash, opens, file_id, directory_id, path, overwrite, description, created_by_user_id, created_by_key_id, created_by_connection_id, created_at, expires_at)
                    VALUES (@Id, @ShelfId, @Kind, @CodeHash, @Opens, @FileId, @DirectoryId, @Path, @Overwrite, @Description, @CreatedByUserId, @CreatedByKeyId, @CreatedByConnectionId, @CreatedAt, @ExpiresAt)";

                return await dbSession.Connection.ExecuteAsync(query, entity, transaction: dbSession.Transaction);
            }, session);
        }

        /// <inheritdoc />
        public async Task<StoredLink?> GetLiveByCodeHashAsync(byte[] codeHash, DateTimeOffset now, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $@"
                    SELECT {SelectColumns}
                    FROM shelf_link link
                    WHERE link.code_hash = @{nameof(codeHash)} AND link.expires_at > @{nameof(now)}";

                LinkEntity? entity = await dbSession.Connection.QuerySingleOrDefaultAsync<LinkEntity>(
                    query, new { codeHash, now }, transaction: dbSession.Transaction);

                return entity?.ToDomain();
            }, session);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<ListedLink>> GetLiveForShelfAsync(Guid shelfId, ShelfCallerReference? madeBy, DateTimeOffset now, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                // entry_path walks up from each link's live file or folder, a directory a step, prefixing
                // each name: each row holds a path below its directory_id, and the row that has reached the
                // shelf's root holds the whole path. A root a link names starts there, as /. One query for
                // the whole list, however many links it holds.
                string query = $@"
                    WITH RECURSIVE entry_path (link_id, directory_id, path) AS (
                        SELECT link.id, f.directory_id, '/' || f.name
                        FROM shelf_link link
                        JOIN file f ON f.id = link.file_id AND f.deleted_at IS NULL
                        WHERE link.shelf_id = @{nameof(shelfId)} AND link.expires_at > @{nameof(now)} AND {MadeByFilter}
                        UNION ALL
                        SELECT link.id, COALESCE(d.parent_id, d.id), CASE WHEN d.parent_id IS NULL THEN '/' ELSE '/' || d.name END
                        FROM shelf_link link
                        JOIN directory d ON d.id = link.directory_id AND d.deleted_at IS NULL
                        WHERE link.shelf_id = @{nameof(shelfId)} AND link.expires_at > @{nameof(now)} AND {MadeByFilter}
                        UNION ALL
                        SELECT entry_path.link_id, d.parent_id, '/' || d.name || entry_path.path
                        FROM entry_path
                        JOIN directory d ON d.id = entry_path.directory_id
                        WHERE d.parent_id IS NOT NULL
                    )
                    SELECT {SelectColumns},
                        COALESCE(maker_user.display_name, maker_key.name, maker_connection.client_name) AS {nameof(LinkEntity.MakerName)},
                        live_entry.path AS {nameof(LinkEntity.LiveEntryPath)}
                    FROM shelf_link link
                    LEFT JOIN user_account maker_user ON maker_user.id = link.created_by_user_id
                    LEFT JOIN shelf_key maker_key ON maker_key.id = link.created_by_key_id
                    LEFT JOIN connection maker_connection ON maker_connection.id = link.created_by_connection_id
                    LEFT JOIN entry_path live_entry ON live_entry.link_id = link.id
                        AND live_entry.directory_id = (SELECT id FROM directory WHERE shelf_id = @{nameof(shelfId)} AND parent_id IS NULL)
                    WHERE link.shelf_id = @{nameof(shelfId)} AND link.expires_at > @{nameof(now)} AND {MadeByFilter}
                    ORDER BY link.created_at DESC, link.id";

                MakerFilter filter = MakerFilter.For(madeBy);
                IEnumerable<LinkEntity> entities = await dbSession.Connection.QueryAsync<LinkEntity>(
                    query, new { shelfId, now, filter.MakerUserId, filter.MakerKeyId, filter.MakerConnectionId }, transaction: dbSession.Transaction);

                return (IReadOnlyList<ListedLink>)entities
                    .Select(entity => new ListedLink(entity.ToDomain(), entity.MakerName, entity.LiveEntryPath))
                    .ToList();
            }, session);
        }

        /// <inheritdoc />
        public async Task<bool> DeleteAsync(Guid shelfId, Guid id, ShelfCallerReference? madeBy, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $@"
                    DELETE FROM shelf_link
                    WHERE id = @{nameof(id)} AND shelf_id = @{nameof(shelfId)} AND {MadeByFilter}";

                MakerFilter filter = MakerFilter.For(madeBy);
                return await dbSession.Connection.ExecuteAsync(
                    query, new { id, shelfId, filter.MakerUserId, filter.MakerKeyId, filter.MakerConnectionId }, transaction: dbSession.Transaction) > 0;
            }, session);
        }

        /// <inheritdoc />
        public async Task DeleteMadeByAsync(ShelfCallerReference madeBy, IDbSession? session = null)
        {
            await UseSessionAsync(async (dbSession) =>
            {
                MakerFilter filter = MakerFilter.For(madeBy);
                await dbSession.Connection.ExecuteAsync(
                    $"DELETE FROM shelf_link WHERE {MadeByFilter}",
                    new { filter.MakerUserId, filter.MakerKeyId, filter.MakerConnectionId },
                    transaction: dbSession.Transaction);
            }, session);
        }

        /// <inheritdoc />
        public async Task<int> DeleteExpiredAsync(DateTimeOffset now, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                return await dbSession.Connection.ExecuteAsync(
                    $"DELETE FROM shelf_link WHERE expires_at <= @{nameof(now)}", new { now }, transaction: dbSession.Transaction);
            }, session);
        }

        /// <summary><see cref="MadeByFilter"/>'s parameters: one maker's id in its column, or neither for every maker.</summary>
        private sealed record MakerFilter(Guid? MakerUserId, Guid? MakerKeyId, Guid? MakerConnectionId)
        {
            public static MakerFilter For(ShelfCallerReference? madeBy)
            {
                return new MakerFilter(IdOf(madeBy, ShelfCallerKind.User), IdOf(madeBy, ShelfCallerKind.Key), IdOf(madeBy, ShelfCallerKind.Connection));
            }
        }

        /// <summary>The reference's id when it is of <paramref name="kind"/>, the value of that kind's maker column; else null.</summary>
        private static Guid? IdOf(ShelfCallerReference? reference, ShelfCallerKind kind)
        {
            return reference?.Kind == kind ? reference.Id : null;
        }

        internal class LinkEntity
        {
            public Guid Id { get; set; }
            public Guid ShelfId { get; set; }
            public string Kind { get; set; } = string.Empty;
            public byte[] CodeHash { get; set; } = [];
            public string? Opens { get; set; }
            public Guid? FileId { get; set; }
            public Guid? DirectoryId { get; set; }
            public string? Path { get; set; }
            public bool? Overwrite { get; set; }
            public string? Description { get; set; }
            public Guid? CreatedByUserId { get; set; }
            public Guid? CreatedByKeyId { get; set; }
            public Guid? CreatedByConnectionId { get; set; }
            public DateTimeOffset CreatedAt { get; set; }
            public DateTimeOffset ExpiresAt { get; set; }
            public string MakerName { get; set; } = string.Empty;
            public string? LiveEntryPath { get; set; }

            public static LinkEntity From(StoredLink stored, byte[] codeHash)
            {
                LinkRecord link = stored.Link;
                return new LinkEntity
                {
                    Id = link.Id,
                    ShelfId = link.ShelfId,
                    Kind = stored.Kind,
                    CodeHash = codeHash,
                    Opens = stored.Target.Opens,
                    FileId = stored.Target.FileId,
                    DirectoryId = stored.Target.DirectoryId,
                    Path = stored.Target.Path,
                    Overwrite = stored.Target.Overwrite,
                    Description = stored.Target.Description,
                    CreatedByUserId = IdOf(link.CreatedBy, ShelfCallerKind.User),
                    CreatedByKeyId = IdOf(link.CreatedBy, ShelfCallerKind.Key),
                    CreatedByConnectionId = IdOf(link.CreatedBy, ShelfCallerKind.Connection),
                    CreatedAt = link.CreatedAt,
                    ExpiresAt = link.ExpiresAt,
                };
            }

            public StoredLink ToDomain()
            {
                // The table's CHECK holds exactly one maker.
                ShelfCallerReference createdBy = CreatedByUserId is Guid userId ? new ShelfCallerReference(ShelfCallerKind.User, userId)
                    : CreatedByKeyId is Guid keyId ? new ShelfCallerReference(ShelfCallerKind.Key, keyId)
                    : new ShelfCallerReference(ShelfCallerKind.Connection, CreatedByConnectionId!.Value);

                LinkRecord link = new LinkRecord
                {
                    Id = Id,
                    ShelfId = ShelfId,
                    CreatedBy = createdBy,
                    CreatedAt = CreatedAt,
                    ExpiresAt = ExpiresAt,
                };

                LinkColumns target = new LinkColumns
                {
                    Opens = Opens,
                    FileId = FileId,
                    DirectoryId = DirectoryId,
                    Path = Path,
                    Overwrite = Overwrite,
                    Description = Description,
                };

                return new StoredLink(link, Kind, target);
            }
        }
    }
}
