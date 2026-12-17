using System.Data.Common;
using System.Text.Json;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.ChangeLog.Models;
using ByteShelf.Server.ChangeLog.Repositories;
using ByteShelf.Server.Metadata.Services;
using ByteShelf.Server.Shared.Database;
using ByteShelf.Server.Storage.Models;
using ByteShelfCommon;
using EasyReasy.Database;
using EasyReasy.Database.Mapping;

namespace ByteShelf.Server.Storage.Repositories
{
    public class FileRepository : RepositoryBase, IFileRepository
    {
        private const string SelectColumns = $@"
            id,
            shelf_id AS {nameof(FileEntity.ShelfId)},
            directory_id AS {nameof(FileEntity.DirectoryId)},
            name,
            content_type AS {nameof(FileEntity.ContentType)},
            size_bytes AS {nameof(FileEntity.SizeBytes)},
            sha256,
            created_at AS {nameof(FileEntity.CreatedAt)},
            updated_at AS {nameof(FileEntity.UpdatedAt)},
            description,
            encrypted,
            deleted_at AS {nameof(FileEntity.DeletedAt)},
            deletion_id AS {nameof(FileEntity.DeletionId)}";

        private const string InsertSql = @"
            INSERT INTO file (id, shelf_id, directory_id, name, content_type, size_bytes, sha256, created_at, updated_at, description, encrypted, deleted_at, deletion_id, name_fold, description_fold, media_type)
            VALUES (@Id, @ShelfId, @DirectoryId, @Name, @ContentType, @SizeBytes, @Sha256, @CreatedAt, @UpdatedAt, @Description, @Encrypted, @DeletedAt, @DeletionId, @NameFold, @DescriptionFold, @MediaType)";

        private static readonly string UpsertReplicatedSql = UpsertSql.OnIdConflict(InsertSql);

        private readonly IChangeLogRepository _changeLog;
        private readonly MetadataUpkeep _metadataUpkeep;
        private readonly FileOwnedTables _ownedTables;

        public FileRepository(DbDataSource dataSource, IDbSessionFactory sessionFactory, IChangeLogRepository changeLog, MetadataUpkeep metadataUpkeep, FileOwnedTables ownedTables)
            : base(dataSource, sessionFactory)
        {
            _changeLog = changeLog;
            _metadataUpkeep = metadataUpkeep;
            _ownedTables = ownedTables;
        }

        /// <inheritdoc />
        public async Task<FileRecord?> GetByIdAsync(Guid id, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $"SELECT {SelectColumns} FROM file WHERE id = @{nameof(id)}";

                FileEntity? entity = await dbSession.Connection.QuerySingleOrDefaultAsync<FileEntity>(
                    query, new { id }, transaction: dbSession.Transaction);

                return entity?.ToDomain();
            }, session);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyDictionary<Guid, Guid>> GetShelfIdsAsync(IReadOnlyCollection<Guid> ids, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string idsJson = GuidTypeHandler.ToJsonArray(ids);
                string query = $@"
                    SELECT file.id, file.shelf_id AS {nameof(FileEntity.ShelfId)}
                    FROM json_each(@{nameof(idsJson)}) AS asked
                    JOIN file ON file.id = asked.value";

                IEnumerable<FileEntity> entities = await dbSession.Connection.QueryAsync<FileEntity>(
                    query, new { idsJson }, transaction: dbSession.Transaction);

                return (IReadOnlyDictionary<Guid, Guid>)entities.ToDictionary(entity => entity.Id, entity => entity.ShelfId);
            }, session);
        }

        /// <inheritdoc />
        public async Task<FileRecord?> GetLiveByNameAsync(Guid directoryId, string name, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $@"
                    SELECT {SelectColumns}
                    FROM file
                    WHERE directory_id = @{nameof(directoryId)} AND name = @{nameof(name)} AND deleted_at IS NULL";

                FileEntity? entity = await dbSession.Connection.QuerySingleOrDefaultAsync<FileEntity>(
                    query, new { directoryId, name }, transaction: dbSession.Transaction);

                return entity?.ToDomain();
            }, session);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<FileRecord>> GetLiveInDirectoryAsync(Guid directoryId, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $@"
                    SELECT {SelectColumns}
                    FROM file
                    WHERE directory_id = @{nameof(directoryId)} AND deleted_at IS NULL
                    ORDER BY name";

                IEnumerable<FileEntity> entities = await dbSession.Connection.QueryAsync<FileEntity>(
                    query, new { directoryId }, transaction: dbSession.Transaction);

                return (IReadOnlyList<FileRecord>)entities.Select(entity => entity.ToDomain()).ToList();
            }, session);
        }

        /// <inheritdoc />
        public async Task InsertAsync(FileRecord file, Guid? replacedId, IContentsSession session)
        {
            await session.Connection.ExecuteAsync(InsertSql, Parameters(file), transaction: session.Transaction);
            await _changeLog.AppendAsync(ChangeEntityType.File, file.Id, ChangeAction.Added, file, file.CreatedAt, session);
            if (replacedId is Guid replaced)
            {
                await _ownedTables.StoredOverAsync(replaced, file.Id, file.CreatedAt, session);
            }

            NoteContents(before: null, file, session);
        }

        /// <inheritdoc />
        public async Task<bool> SoftDeleteAsync(Guid id, Guid deletionId, DateTimeOffset deletedAt, IDbSession session)
        {
            string query = $@"
                UPDATE file
                SET deleted_at = @{nameof(deletedAt)}, deletion_id = @{nameof(deletionId)}, updated_at = @{nameof(deletedAt)}
                WHERE id = @{nameof(id)} AND deleted_at IS NULL
                RETURNING {SelectColumns}";

            FileEntity? deleted = await session.Connection.QuerySingleOrDefaultAsync<FileEntity>(
                query, new { id, deletionId, deletedAt }, transaction: session.Transaction);

            if (deleted == null)
            {
                return false;
            }

            await _changeLog.AppendAsync(ChangeEntityType.File, id, ChangeAction.Deleted, deleted.ToDomain(), deletedAt, session);
            return true;
        }

        /// <inheritdoc />
        public async Task<int> SoftDeleteInDirectoriesAsync(IReadOnlyList<Guid> directoryIds, Guid deletionId, DateTimeOffset deletedAt, IDbSession session)
        {
            string directoryIdsJson = GuidTypeHandler.ToJsonArray(directoryIds);

            string query = $@"
                UPDATE file
                SET deleted_at = @{nameof(deletedAt)}, deletion_id = @{nameof(deletionId)}, updated_at = @{nameof(deletedAt)}
                WHERE deleted_at IS NULL AND directory_id IN (SELECT value FROM json_each(@{nameof(directoryIdsJson)}))
                RETURNING {SelectColumns}";

            List<FileEntity> deleted = (await session.Connection.QueryAsync<FileEntity>(
                query, new { directoryIdsJson, deletionId, deletedAt }, transaction: session.Transaction)).ToList();

            foreach (FileEntity file in deleted)
            {
                await _changeLog.AppendAsync(ChangeEntityType.File, file.Id, ChangeAction.Deleted, file.ToDomain(), deletedAt, session);
            }

            return deleted.Count;
        }

        /// <inheritdoc />
        public async Task<FileRecord?> MoveAsync(Guid id, Guid directoryId, string name, DateTimeOffset movedAt, IDbSession session)
        {
            string nameFold = NameFold(name);
            string query = $@"
                UPDATE file
                SET directory_id = @{nameof(directoryId)}, name = @{nameof(name)}, name_fold = @{nameof(nameFold)}, updated_at = @{nameof(movedAt)}
                WHERE id = @{nameof(id)} AND deleted_at IS NULL
                RETURNING {SelectColumns}";

            FileEntity? moved = await session.Connection.QuerySingleOrDefaultAsync<FileEntity>(
                query, new { id, directoryId, name, nameFold, movedAt }, transaction: session.Transaction);

            if (moved == null)
            {
                return null;
            }

            FileRecord record = moved.ToDomain();
            await _changeLog.AppendAsync(ChangeEntityType.File, id, ChangeAction.Moved, record, movedAt, session);
            return record;
        }

        /// <inheritdoc />
        public async Task<FileRecord?> SetDescriptionAsync(Guid id, string? description, DateTimeOffset at, IDbSession session)
        {
            string? descriptionFold = DescriptionFold(description);
            string query = $@"
                UPDATE file
                SET description = @{nameof(description)}, description_fold = @{nameof(descriptionFold)}, updated_at = @{nameof(at)}
                WHERE id = @{nameof(id)} AND deleted_at IS NULL
                RETURNING {SelectColumns}";

            FileEntity? updated = await session.Connection.QuerySingleOrDefaultAsync<FileEntity>(
                query, new { id, description, descriptionFold, at }, transaction: session.Transaction);

            if (updated == null)
            {
                return null;
            }

            FileRecord record = updated.ToDomain();
            await _changeLog.AppendAsync(ChangeEntityType.File, id, ChangeAction.Updated, record, at, session);
            return record;
        }

        /// <inheritdoc />
        public async Task<FileRecord?> SwapContentAsync(Guid id, string expectedSha256, string sha256, long sizeBytes, bool encrypted, DateTimeOffset at, IContentsSession session)
        {
            FileRecord? file = await GetByIdAsync(id, session);
            if (file == null || file.DeletedAt != null || file.Sha256 != expectedSha256)
            {
                return null;
            }

            FileRecord swappedFile = await _metadataUpkeep.AroundSwapAsync(id, expectedSha256, at, session, async () =>
            {
                string query = $@"
                    UPDATE file
                    SET sha256 = @{nameof(sha256)}, size_bytes = @{nameof(sizeBytes)}, encrypted = @{nameof(encrypted)}, updated_at = @{nameof(at)}
                    WHERE id = @{nameof(id)}
                    RETURNING {SelectColumns}";

                FileEntity swapped = await session.Connection.QuerySingleAsync<FileEntity>(
                    query, new { id, sha256, sizeBytes, encrypted, at }, transaction: session.Transaction);

                FileRecord record = swapped.ToDomain();
                await _changeLog.AppendAsync(ChangeEntityType.File, id, ChangeAction.Swapped, record, at, session);
                NoteContents(file, record, session);
                return record;
            });

            await _ownedTables.LogAgainAsync([id], at, session);
            return swappedFile;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<(FileRecord File, string Path)>> GetLiveSubtreeAsync(Guid directoryId, string directoryPath, int? maxDepth, string? after, int maxRows, IDbSession? session = null)
        {
            SubtreeWalk walk = SubtreeWalk.ForFiles(directoryId, directoryPath, maxDepth);
            return await GetWalkedAsync(SubtreeWalk.Sql, walk.Parameters(), "file.deleted_at IS NULL", after, maxRows, session);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<(FileRecord File, string Path)>> GetDeletionSubtreeAsync(Guid containerId, string containerPath, Guid deletionId, string? under, string? after, int maxRows, IDbSession? session = null)
        {
            DeletionWalk walk = DeletionWalk.From(containerId, containerPath, deletionId, under);
            return await GetWalkedAsync(
                DeletionWalk.Sql,
                walk.Parameters(),
                $"file.deletion_id = @{nameof(walk.DeletionId)} AND {DeletionWalk.Keeps(nameof(FileSearchEntity.FullPath))}",
                after,
                maxRows,
                session);
        }

        /// <summary>Notes what a row's change from <paramref name="before"/>, null when it is new here, means for the contents it held and holds.</summary>
        private static void NoteContents(FileRecord? before, FileRecord after, IContentsSession session)
        {
            // Told by what it holds, not by what was done: a replica's whole copy holds only a file's newest entry, so
            // a swap followed by a move arrives as a move. By the very same bytes too: an age file may be stored as plain.
            bool changed = before == null || before.Sha256 != after.Sha256 || before.Encrypted != after.Encrypted;
            if (before != null && changed)
            {
                session.Release(before.Sha256);
            }

            if (changed && IsLiveAndPlain(after))
            {
                session.Store(after.Sha256);
            }
        }

        private static bool IsLiveAndPlain(FileRecord file)
        {
            return !file.Encrypted && file.DeletedAt == null;
        }

        /// <summary>
        /// The files in the directories <paramref name="walkSql"/> walks that meet <paramref name="condition"/>,
        /// by path after <paramref name="after"/>, with their paths: one page of a tree listing.
        /// </summary>
        /// <param name="parameters">The walk's parameters, under the names its SQL and the condition use.</param>
        private async Task<IReadOnlyList<(FileRecord File, string Path)>> GetWalkedAsync(string walkSql, DynamicParameters parameters, string condition, string? after, int maxRows, IDbSession? session)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $@"
                    {walkSql}
                    SELECT {SelectColumns}, tree.node_path || '/' || file.name AS {nameof(FileSearchEntity.FullPath)}
                    FROM file JOIN tree ON file.directory_id = tree.node_id
                    WHERE {condition}
                      AND (@{nameof(after)} IS NULL OR {nameof(FileSearchEntity.FullPath)} > @{nameof(after)})
                    ORDER BY {nameof(FileSearchEntity.FullPath)}
                    LIMIT @{nameof(maxRows)}";

                parameters.Add(nameof(after), after);
                parameters.Add(nameof(maxRows), maxRows);
                return WithPaths(await dbSession.Connection.QueryAsync<FileSearchEntity>(query, parameters, transaction: dbSession.Transaction));
            }, session);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<(FileRecord File, string Path)>> SearchAsync(Guid directoryId, string directoryPath, FileSearch search, ShelfCallerReference searcher, int maxRows, IDbSession? session = null)
        {
            string? after = search.After;
            (string foundSql, DynamicParameters parameters) = Found(directoryId, directoryPath, search, searcher);
            parameters.Add(nameof(after), after);
            parameters.Add(nameof(maxRows), maxRows);

            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $@"
                    {SubtreeWalk.Sql}
                    {foundSql}
                      AND (@{nameof(after)} IS NULL OR {nameof(FileSearchEntity.FullPath)} > @{nameof(after)})
                    ORDER BY {nameof(FileSearchEntity.FullPath)}
                    LIMIT @{nameof(maxRows)}";

                return WithPaths(await dbSession.Connection.QueryAsync<FileSearchEntity>(query, parameters, transaction: dbSession.Transaction));
            }, session);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<(FileRecord File, string Path)>> FindDuplicatesAsync(Guid directoryId, string directoryPath, DuplicateSearch search, ShelfCallerReference searcher, int maxGroups, IDbSession? session = null)
        {
            long? afterBytes = search.After?.RepeatedBytes;
            string? afterSha256 = search.After?.Sha256;
            (string foundSql, DynamicParameters parameters) = Found(directoryId, directoryPath, search, searcher);
            parameters.Add(nameof(afterBytes), afterBytes);
            parameters.Add(nameof(afterSha256), afterSha256);
            parameters.Add(nameof(maxGroups), maxGroups);

            return await UseSessionAsync(async (dbSession) =>
            {
                // Grouped and paged here, so a page reads only its own groups' files; the order is the one
                // DuplicateSearchResults.Page puts the groups in. A group's files all have its size.
                string query = $@"
                    {SubtreeWalk.Sql},
                    found AS (
                        {foundSql}
                          AND file.encrypted = 0 AND file.size_bytes > 0
                    ),
                    duplicated AS (
                        SELECT sha256 AS group_sha256, (count(*) - 1) * max({nameof(FileEntity.SizeBytes)}) AS repeated_bytes
                        FROM found
                        GROUP BY sha256
                        HAVING count(*) > 1
                    ),
                    page AS (
                        SELECT group_sha256, repeated_bytes
                        FROM duplicated
                        WHERE @{nameof(afterBytes)} IS NULL
                           OR repeated_bytes < @{nameof(afterBytes)}
                           OR (repeated_bytes = @{nameof(afterBytes)} AND group_sha256 > @{nameof(afterSha256)})
                        ORDER BY repeated_bytes DESC, group_sha256
                        LIMIT @{nameof(maxGroups)}
                    )
                    SELECT found.*
                    FROM found JOIN page ON found.sha256 = page.group_sha256
                    ORDER BY page.repeated_bytes DESC, page.group_sha256, found.{nameof(FileSearchEntity.FullPath)}";

                return WithPaths(await dbSession.Connection.QueryAsync<FileSearchEntity>(query, parameters, transaction: dbSession.Transaction));
            }, session);
        }

        /// <summary>
        /// What a search finds: the live files under <see cref="SubtreeWalk.Sql"/>'s directory that meet the
        /// criteria (normalized) as <paramref name="searcher"/> asks them, each with its full path. The SQL ends in its
        /// WHERE clause so a query can add conditions, and the parameters are those it and the walk read.
        /// </summary>
        private static (string Sql, DynamicParameters Parameters) Found(Guid directoryId, string directoryPath, FileCriteria criteria, ShelfCallerReference searcher)
        {
            DynamicParameters parameters = SubtreeWalk.ForFiles(directoryId, directoryPath, depth: null).Parameters();
            string sql = $@"
                SELECT {SelectColumns}, tree.node_path || '/' || file.name AS {nameof(FileSearchEntity.FullPath)}
                FROM file JOIN tree ON file.directory_id = tree.node_id
                {SearchCriteria.Join}
                WHERE file.deleted_at IS NULL
                  AND {SearchCriteria.Of(criteria, searcher).ToSql(parameters)}";
            return (sql, parameters);
        }

        /// <summary>The rows a query of files with their full paths answered, as records with those paths.</summary>
        private static IReadOnlyList<(FileRecord File, string Path)> WithPaths(IEnumerable<FileSearchEntity> entities)
        {
            return entities.Select(entity => (entity.ToDomain(), entity.FullPath)).ToList();
        }

        /// <inheritdoc />
        public async Task<bool> DeletionHoldsPlainFileAsync(Guid deletionId, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $"SELECT EXISTS (SELECT 1 FROM file WHERE deletion_id = @{nameof(deletionId)} AND encrypted = 0)";
                return await dbSession.Connection.ExecuteScalarAsync<bool>(query, new { deletionId }, transaction: dbSession.Transaction);
            }, session);
        }

        /// <inheritdoc />
        public async Task<int> RestoreDeletionAsync(Guid deletionId, DateTimeOffset restoredAt, IDbSession session)
        {
            string query = $@"
                UPDATE file
                SET deleted_at = NULL, deletion_id = NULL, updated_at = @{nameof(restoredAt)}
                WHERE deletion_id = @{nameof(deletionId)}
                RETURNING {SelectColumns}";

            List<FileEntity> restored = (await session.Connection.QueryAsync<FileEntity>(
                query, new { deletionId, restoredAt }, transaction: session.Transaction)).ToList();

            foreach (FileEntity entity in restored)
            {
                await _changeLog.AppendAsync(ChangeEntityType.File, entity.Id, ChangeAction.Restored, entity.ToDomain(), restoredAt, session);
            }

            await _ownedTables.LogAgainAsync(restored.Select(entity => entity.Id).ToList(), restoredAt, session);
            return restored.Count;
        }

        /// <inheritdoc />
        public async Task<int> ExpireTrashAsync(Guid shelfId, DateTimeOffset deletedAt, IDbSession session)
        {
            string query = $@"
                UPDATE file
                SET deleted_at = @{nameof(deletedAt)}
                WHERE shelf_id = @{nameof(shelfId)} AND deleted_at IS NOT NULL";

            return await session.Connection.ExecuteAsync(query, new { shelfId, deletedAt }, transaction: session.Transaction);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<FileRecord>> GetTrashedBeforeAsync(DateTimeOffset deletedBefore, Guid? shelfId, IReadOnlyCollection<string> skippedContents, int limit, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string skippedJson = JsonSerializer.Serialize(skippedContents);
                string query = $@"
                    SELECT {SelectColumns}
                    FROM file
                    WHERE deleted_at IS NOT NULL AND deleted_at < @{nameof(deletedBefore)}
                      AND (@{nameof(shelfId)} IS NULL OR shelf_id = @{nameof(shelfId)})
                      AND sha256 NOT IN (SELECT value FROM json_each(@{nameof(skippedJson)}))
                    ORDER BY deleted_at
                    LIMIT @{nameof(limit)}";

                IEnumerable<FileEntity> entities = await dbSession.Connection.QueryAsync<FileEntity>(
                    query, new { deletedBefore, shelfId, skippedJson, limit }, transaction: dbSession.Transaction);

                return (IReadOnlyList<FileRecord>)entities.Select(entity => entity.ToDomain()).ToList();
            }, session);
        }

        /// <inheritdoc />
        public async Task<bool> PurgeAsync(Guid id, DateTimeOffset purgedAt, IContentsSession session)
        {
            string query = $"DELETE FROM file WHERE id = @{nameof(id)} AND deleted_at IS NOT NULL RETURNING sha256";

            string? sha256 = await session.Connection.QuerySingleOrDefaultAsync<string?>(
                query, new { id }, transaction: session.Transaction);

            if (sha256 == null)
            {
                return false;
            }

            session.Release(sha256);
            await _changeLog.AppendAsync<FileRecord>(ChangeEntityType.File, id, ChangeAction.Purged, null, purgedAt, session);
            return true;
        }

        /// <inheritdoc />
        public async Task UpsertReplicatedAsync(FileRecord file, string action, Guid displacedDeletionId, DateTimeOffset at, IContentsSession session)
        {
            FileRecord? here = await GetByIdAsync(file.Id, session);
            if (file.DeletedAt == null)
            {
                FileRecord? holder = await GetLiveByNameAsync(file.DirectoryId, file.Name, session);
                if (holder != null && holder.Id != file.Id)
                {
                    await SoftDeleteAsync(holder.Id, displacedDeletionId, at, session);
                }
            }

            await session.Connection.ExecuteAsync(UpsertReplicatedSql, Parameters(file), transaction: session.Transaction);
            await _changeLog.AppendAsync(ChangeEntityType.File, file.Id, action, file, at, session);
            NoteContents(here, file, session);
        }

        /// <inheritdoc />
        public async Task PurgeForShelfAsync(Guid shelfId, DateTimeOffset purgedAt, IContentsSession session)
        {
            IEnumerable<string> held = await session.Connection.QueryAsync<string>(
                $"SELECT DISTINCT sha256 FROM file WHERE shelf_id = @{nameof(shelfId)}", new { shelfId }, transaction: session.Transaction);
            foreach (string sha256 in held)
            {
                session.Release(sha256);
            }

            string query = $"DELETE FROM file WHERE shelf_id = @{nameof(shelfId)} RETURNING id";
            await _changeLog.DeleteAndLogAsync(ChangeEntityType.File, query, new { shelfId }, purgedAt, session);
        }

        /// <inheritdoc />
        public async Task<bool> IsObjectReferencedAsync(string sha256, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $"SELECT EXISTS (SELECT 1 FROM file WHERE sha256 = @{nameof(sha256)})";

                long exists = await dbSession.Connection.QuerySingleAsync<long>(
                    query, new { sha256 }, transaction: dbSession.Transaction);

                return exists != 0;
            }, session);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<string>> GetReferencedObjectsAsync(IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                IEnumerable<string> hashes = await dbSession.Connection.QueryAsync<string>(
                    "SELECT DISTINCT sha256 FROM file ORDER BY sha256", transaction: dbSession.Transaction);

                return (IReadOnlyList<string>)hashes.ToList();
            }, session);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<FileRecord>> GetLiveWithObjectAsync(string sha256, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $"SELECT {SelectColumns} FROM file WHERE sha256 = @{nameof(sha256)} AND deleted_at IS NULL";

                IEnumerable<FileEntity> entities = await dbSession.Connection.QueryAsync<FileEntity>(
                    query, new { sha256 }, transaction: dbSession.Transaction);

                return (IReadOnlyList<FileRecord>)entities.Select(entity => entity.ToDomain()).ToList();
            }, session);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyDictionary<Guid, int>> CountByShelfWithObjectAsync(string sha256, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $"SELECT shelf_id AS {nameof(ShelfCount.ShelfId)}, COUNT(*) AS {nameof(ShelfCount.Rows)} FROM file WHERE sha256 = @{nameof(sha256)} GROUP BY shelf_id";
                IEnumerable<ShelfCount> counts = await dbSession.Connection.QueryAsync<ShelfCount>(query, new { sha256 }, transaction: dbSession.Transaction);
                return (IReadOnlyDictionary<Guid, int>)counts.ToDictionary(count => count.ShelfId, count => (int)count.Rows);
            }, session);
        }

        /// <inheritdoc />
        public async Task<int> PurgeAllWithObjectAsync(string sha256, DateTimeOffset purgedAt, IDbSession session)
        {
            string query = $"DELETE FROM file WHERE sha256 = @{nameof(sha256)} RETURNING id";
            return await _changeLog.DeleteAndLogAsync(ChangeEntityType.File, query, new { sha256 }, purgedAt, session);
        }

        private static object Parameters(FileRecord file)
        {
            return new
            {
                file.Id,
                file.ShelfId,
                file.DirectoryId,
                file.Name,
                file.ContentType,
                file.SizeBytes,
                file.Sha256,
                file.CreatedAt,
                file.UpdatedAt,
                file.Description,
                file.Encrypted,
                file.DeletedAt,
                file.DeletionId,
                NameFold = NameFold(file.Name),
                DescriptionFold = DescriptionFold(file.Description),
                MediaType = ContentTypes.MediaTypeOf(file.ContentType),
            };
        }

        // The columns search compares (name_fold, description_fold, media_type) are only ever written through these and Parameters, so
        // each always holds what Common's rules make of the row's own name, description and type.
        private static string NameFold(string name)
        {
            return FileCriteria.Fold(name);
        }

        private static string? DescriptionFold(string? description)
        {
            return description == null ? null : FileCriteria.Fold(description);
        }

        internal sealed class FileSearchEntity : FileEntity
        {
            public string FullPath { get; set; } = string.Empty;
        }

        private sealed class ShelfCount
        {
            public Guid ShelfId { get; set; }
            public long Rows { get; set; }
        }

        internal class FileEntity
        {
            public Guid Id { get; set; }
            public Guid ShelfId { get; set; }
            public Guid DirectoryId { get; set; }
            public string Name { get; set; } = string.Empty;
            public string ContentType { get; set; } = string.Empty;
            public long SizeBytes { get; set; }
            public string Sha256 { get; set; } = string.Empty;
            public DateTimeOffset CreatedAt { get; set; }
            public DateTimeOffset UpdatedAt { get; set; }
            public string? Description { get; set; }
            public bool Encrypted { get; set; }
            public DateTimeOffset? DeletedAt { get; set; }
            public Guid? DeletionId { get; set; }

            public FileRecord ToDomain()
            {
                return new FileRecord
                {
                    Id = Id,
                    ShelfId = ShelfId,
                    DirectoryId = DirectoryId,
                    Name = Name,
                    ContentType = ContentType,
                    SizeBytes = SizeBytes,
                    Sha256 = Sha256,
                    CreatedAt = CreatedAt,
                    UpdatedAt = UpdatedAt,
                    Description = Description,
                    Encrypted = Encrypted,
                    DeletedAt = DeletedAt,
                    DeletionId = DeletionId,
                };
            }
        }
    }
}
