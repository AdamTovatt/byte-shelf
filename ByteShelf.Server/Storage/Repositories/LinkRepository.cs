using System.Data.Common;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Storage.Models;
using ByteShelfCommon;
using EasyReasy.Database;
using EasyReasy.Database.Mapping;

namespace ByteShelf.Server.Storage.Repositories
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
            link.created_at AS {nameof(LinkEntity.CreatedAt)},
            link.expires_at AS {nameof(LinkEntity.ExpiresAt)}";

        // Matches every row when both are null, else the rows of the one maker given: a row names exactly
        // one. Unqualified, for the DELETE too; no table it is joined with has these columns.
        private const string MadeByFilter = $@"
            (@{nameof(MakerFilter.MakerUserId)} IS NULL OR created_by_user_id = @{nameof(MakerFilter.MakerUserId)})
            AND (@{nameof(MakerFilter.MakerKeyId)} IS NULL OR created_by_key_id = @{nameof(MakerFilter.MakerKeyId)})";

        private const string Share = "share";
        private const string Upload = "upload";
        private const string OpensPage = "page";
        private const string OpensFile = "file";

        public LinkRepository(DbDataSource dataSource, IDbSessionFactory sessionFactory)
            : base(dataSource, sessionFactory)
        {
        }

        /// <inheritdoc />
        public async Task InsertAsync(LinkRecord link, byte[]? codeHash, IDbSession? session = null)
        {
            LinkEntity entity = LinkEntity.From(link, codeHash);
            await UseSessionAsync(async (dbSession) =>
            {
                string query = @"
                    INSERT INTO shelf_link (id, shelf_id, kind, code_hash, opens, file_id, directory_id, path, overwrite, description, created_by_user_id, created_by_key_id, created_at, expires_at)
                    VALUES (@Id, @ShelfId, @Kind, @CodeHash, @Opens, @FileId, @DirectoryId, @Path, @Overwrite, @Description, @CreatedByUserId, @CreatedByKeyId, @CreatedAt, @ExpiresAt)";

                return await dbSession.Connection.ExecuteAsync(query, entity, transaction: dbSession.Transaction);
            }, session);
        }

        /// <inheritdoc />
        public async Task<LinkRecord?> GetLiveAsync(Guid id, DateTimeOffset now, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $@"
                    SELECT {SelectColumns}
                    FROM shelf_link link
                    WHERE link.id = @{nameof(id)} AND link.expires_at > @{nameof(now)}";

                LinkEntity? entity = await dbSession.Connection.QuerySingleOrDefaultAsync<LinkEntity>(
                    query, new { id, now }, transaction: dbSession.Transaction);

                return entity?.ToDomain();
            }, session);
        }

        /// <inheritdoc />
        public async Task<LinkRecord?> GetLiveByCodeHashAsync(byte[] codeHash, DateTimeOffset now, IDbSession? session = null)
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
        public async Task<IReadOnlyList<ListedLinkRecord>> GetLiveForShelfAsync(Guid shelfId, ShelfCallerReference? madeBy, DateTimeOffset now, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                // entry_path walks up from each share link's live file or folder, a directory a step,
                // prefixing each name: each row holds a path below its directory_id, and the row that has
                // reached the shelf's root holds the whole path. A shared root starts there, as /. One
                // query for the whole list, however many links it holds.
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
                        COALESCE(maker_user.display_name, maker_key.name) AS {nameof(LinkEntity.MakerName)},
                        live_entry.path AS {nameof(LinkEntity.LiveEntryPath)}
                    FROM shelf_link link
                    LEFT JOIN user_account maker_user ON maker_user.id = link.created_by_user_id
                    LEFT JOIN shelf_key maker_key ON maker_key.id = link.created_by_key_id
                    LEFT JOIN entry_path live_entry ON live_entry.link_id = link.id
                        AND live_entry.directory_id = (SELECT id FROM directory WHERE shelf_id = @{nameof(shelfId)} AND parent_id IS NULL)
                    WHERE link.shelf_id = @{nameof(shelfId)} AND link.expires_at > @{nameof(now)} AND {MadeByFilter}
                    ORDER BY link.created_at DESC, link.id";

                MakerFilter filter = MakerFilter.For(madeBy);
                IEnumerable<LinkEntity> entities = await dbSession.Connection.QueryAsync<LinkEntity>(
                    query, new { shelfId, now, filter.MakerUserId, filter.MakerKeyId }, transaction: dbSession.Transaction);

                return (IReadOnlyList<ListedLinkRecord>)entities
                    .Select(entity => new ListedLinkRecord(entity.ToDomain(), entity.MakerName, entity.LiveEntryPath))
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
                    query, new { id, shelfId, filter.MakerUserId, filter.MakerKeyId }, transaction: dbSession.Transaction) > 0;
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

        private static string ToColumn(ShelfLinkKind kind)
        {
            return kind switch
            {
                ShelfLinkKind.Share => Share,
                ShelfLinkKind.Upload => Upload,
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a link kind."),
            };
        }

        private static string ToColumn(ShareOpens opens)
        {
            return opens switch
            {
                ShareOpens.Page => OpensPage,
                ShareOpens.File => OpensFile,
                _ => throw new ArgumentOutOfRangeException(nameof(opens), opens, "Not a way a link opens."),
            };
        }

        private static ShareOpens ToOpens(string? column)
        {
            return column switch
            {
                OpensPage => ShareOpens.Page,
                OpensFile => ShareOpens.File,
                _ => throw new InvalidOperationException($"'{column}' is not a stored way a link opens."),
            };
        }

        /// <summary><see cref="MadeByFilter"/>'s parameters: one maker's id in its column, or neither for every maker.</summary>
        private sealed record MakerFilter(Guid? MakerUserId, Guid? MakerKeyId)
        {
            public static MakerFilter For(ShelfCallerReference? madeBy)
            {
                return new MakerFilter(
                    madeBy is { Kind: ShelfCallerKind.User } ? madeBy.Id : null,
                    madeBy is { Kind: ShelfCallerKind.Key } ? madeBy.Id : null);
            }
        }

        internal class LinkEntity
        {
            public Guid Id { get; set; }
            public Guid ShelfId { get; set; }
            public string Kind { get; set; } = string.Empty;
            public byte[]? CodeHash { get; set; }
            public string? Opens { get; set; }
            public Guid? FileId { get; set; }
            public Guid? DirectoryId { get; set; }
            public string? Path { get; set; }
            public bool? Overwrite { get; set; }
            public string? Description { get; set; }
            public Guid? CreatedByUserId { get; set; }
            public Guid? CreatedByKeyId { get; set; }
            public DateTimeOffset CreatedAt { get; set; }
            public DateTimeOffset ExpiresAt { get; set; }
            public string MakerName { get; set; } = string.Empty;
            public string? LiveEntryPath { get; set; }

            public static LinkEntity From(LinkRecord link, byte[]? codeHash)
            {
                if ((link.Target is ShareLinkTarget) != (codeHash != null))
                {
                    throw new ArgumentException("A share link is stored with the hash of its code, and no other link with one.", nameof(codeHash));
                }

                LinkEntity entity = new LinkEntity
                {
                    Id = link.Id,
                    ShelfId = link.ShelfId,
                    Kind = ToColumn(link.Target.Kind),
                    CodeHash = codeHash,
                    CreatedByUserId = link.CreatedBy.Kind == ShelfCallerKind.User ? link.CreatedBy.Id : null,
                    CreatedByKeyId = link.CreatedBy.Kind == ShelfCallerKind.Key ? link.CreatedBy.Id : null,
                    CreatedAt = link.CreatedAt,
                    ExpiresAt = link.ExpiresAt,
                };

                switch (link.Target)
                {
                    case FileShareTarget file:
                        entity.Opens = ToColumn(file.Opens);
                        entity.FileId = file.FileId;
                        break;
                    case FolderShareTarget folder:
                        entity.Opens = ToColumn(folder.Opens);
                        entity.DirectoryId = folder.DirectoryId;
                        break;
                    case UploadLinkTarget upload:
                        entity.Path = upload.Path;
                        entity.Overwrite = upload.Overwrite;
                        entity.Description = upload.Description;
                        break;
                }

                return entity;
            }

            public LinkRecord ToDomain()
            {
                LinkTarget target = Kind switch
                {
                    Share when DirectoryId is Guid directoryId => new FolderShareTarget(directoryId),
                    Share => new FileShareTarget(FileId!.Value, ToOpens(Opens)),
                    Upload => new UploadLinkTarget(Path!, Overwrite!.Value, Description),
                    _ => throw new InvalidOperationException($"'{Kind}' is not a stored link kind."),
                };

                ShelfCallerReference createdBy = CreatedByUserId is Guid userId
                    ? new ShelfCallerReference(ShelfCallerKind.User, userId)
                    : new ShelfCallerReference(ShelfCallerKind.Key, CreatedByKeyId!.Value);

                return new LinkRecord
                {
                    Id = Id,
                    ShelfId = ShelfId,
                    Target = target,
                    CreatedBy = createdBy,
                    CreatedAt = CreatedAt,
                    ExpiresAt = ExpiresAt,
                };
            }
        }
    }
}
