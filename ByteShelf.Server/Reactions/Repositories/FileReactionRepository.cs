using System.Data.Common;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.ChangeLog.Models;
using ByteShelf.Server.ChangeLog.Repositories;
using ByteShelf.Server.Reactions.Models;
using ByteShelf.Server.Shared.Database;
using ByteShelfCommon;
using EasyReasy.Database;
using EasyReasy.Database.Mapping;

namespace ByteShelf.Server.Reactions.Repositories
{
    public class FileReactionRepository : RepositoryBase, IFileReactionRepository
    {
        private static readonly CallerNameSql ReactorName = CallerColumns.NameSql("reactor", "file_reaction.user_id", "file_reaction.shelf_key_id");

        private const string SelectColumns = $@"
            file_reaction.id,
            file_reaction.file_id AS {nameof(FileReactionEntity.FileId)},
            file_reaction.user_id AS {nameof(FileReactionEntity.UserId)},
            file_reaction.shelf_key_id AS {nameof(FileReactionEntity.ShelfKeyId)},
            file_reaction.reaction,
            file_reaction.created_at AS {nameof(FileReactionEntity.CreatedAt)}";

        private const string InsertSql = @"
            INSERT INTO file_reaction (id, file_id, user_id, shelf_key_id, reaction, created_at)
            VALUES (@Id, @FileId, @UserId, @ShelfKeyId, @Reaction, @CreatedAt)";

        private static readonly string UpsertReplicatedSql = UpsertSql.OnIdConflict(InsertSql);

        private readonly IChangeLogRepository _changeLog;

        public FileReactionRepository(DbDataSource dataSource, IDbSessionFactory sessionFactory, IChangeLogRepository changeLog)
            : base(dataSource, sessionFactory)
        {
            _changeLog = changeLog;
        }

        /// <inheritdoc />
        public string EntityType => ChangeEntityType.FileReaction;

        /// <inheritdoc />
        public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<ReactionCount>>> GetCountsAsync(IReadOnlyCollection<Guid> fileIds, ShelfCallerReference reader, IDbSession? session = null)
        {
            if (fileIds.Count == 0)
            {
                return new Dictionary<Guid, IReadOnlyList<ReactionCount>>();
            }

            return await UseSessionAsync(async (dbSession) =>
            {
                string fileIdsJson = GuidTypeHandler.ToJsonArray(fileIds);
                CallerColumns readerColumns = CallerColumns.Of(reader);
                Guid? readerUserId = readerColumns.UserId;
                Guid? readerKeyId = readerColumns.KeyId;
                string query = $@"
                    SELECT
                        file_id AS {nameof(CountEntity.FileId)},
                        reaction,
                        COUNT(*) AS {nameof(CountEntity.Count)},
                        MAX({CallerColumns.MatchSql("user_id", "shelf_key_id", nameof(readerUserId), nameof(readerKeyId))}) AS {nameof(CountEntity.Mine)}
                    FROM file_reaction
                    WHERE file_id IN (SELECT value FROM json_each(@{nameof(fileIdsJson)}))
                    GROUP BY file_id, reaction";

                IEnumerable<CountEntity> counts = await dbSession.Connection.QueryAsync<CountEntity>(
                    query, new { fileIdsJson, readerUserId, readerKeyId }, transaction: dbSession.Transaction);

                return counts
                    .Select(count => (count.FileId, Count: new ReactionCount { Reaction = FileReactions.Parse(count.Reaction), Count = count.Count, Mine = count.Mine }))
                    .GroupBy(row => row.FileId)
                    .ToDictionary(
                        group => group.Key,
                        group => (IReadOnlyList<ReactionCount>)group.Select(row => row.Count).OrderBy(count => count.Reaction).ToList());
            }, session);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<NamedFileReaction>> GetOfFileAsync(Guid fileId, IDbSession? session = null)
        {
            return await UseSessionAsync(async (dbSession) =>
            {
                string query = $@"
                    SELECT {SelectColumns}, {ReactorName.Select} AS {nameof(FileReactionEntity.ReactorName)}
                    FROM file_reaction
                    {ReactorName.Joins}
                    WHERE file_reaction.file_id = @{nameof(fileId)}
                    ORDER BY file_reaction.created_at, file_reaction.id";

                IEnumerable<FileReactionEntity> entities = await dbSession.Connection.QueryAsync<FileReactionEntity>(
                    query, new { fileId }, transaction: dbSession.Transaction);

                return entities
                    .Select(entity => new NamedFileReaction(entity.ToDomain(), entity.ReactorName))
                    .OrderBy(named => named.Reaction.Reaction)
                    .ToList();
            }, session);
        }

        /// <inheritdoc />
        public async Task<bool> AddAsync(FileReactionRecord reaction, IDbSession session)
        {
            int written = await session.Connection.ExecuteAsync($"{InsertSql} ON CONFLICT (id) DO NOTHING", Parameters(reaction), transaction: session.Transaction);
            if (written == 0)
            {
                return false;
            }

            await _changeLog.AppendAsync(ChangeEntityType.FileReaction, reaction.Id, ChangeAction.Added, reaction, reaction.CreatedAt, session);
            return true;
        }

        /// <inheritdoc />
        public async Task CopyAsync(Guid fromFileId, Guid toFileId, DateTimeOffset at, IDbSession session)
        {
            foreach (FileReactionRecord source in await GetOfFilesAsync([fromFileId], session))
            {
                FileReactionRecord copy = FileReactionRecord.Of(toFileId, source.Reactor, source.Reaction, source.CreatedAt);
                await session.Connection.ExecuteAsync(InsertSql, Parameters(copy), transaction: session.Transaction);
                await _changeLog.AppendAsync(ChangeEntityType.FileReaction, copy.Id, ChangeAction.Added, copy, at, session);
            }
        }

        /// <inheritdoc />
        public async Task LogAgainAsync(IReadOnlyCollection<Guid> fileIds, DateTimeOffset at, IDbSession session)
        {
            foreach (FileReactionRecord reaction in await GetOfFilesAsync(fileIds, session))
            {
                await _changeLog.AppendAsync(ChangeEntityType.FileReaction, reaction.Id, ChangeAction.Updated, reaction, at, session);
            }
        }

        /// <inheritdoc />
        public string Table => "file_reaction";

        /// <inheritdoc />
        public async Task DeleteOfCallerAsync(ShelfCallerReference caller, DateTimeOffset at, IDbSession session)
        {
            CallerColumns columns = CallerColumns.Of(caller);
            Guid? userId = columns.UserId;
            Guid? keyId = columns.KeyId;
            string query = $@"
                DELETE FROM file_reaction
                WHERE {CallerColumns.MatchSql("user_id", "shelf_key_id", nameof(userId), nameof(keyId))}";

            await _changeLog.DeleteAndLogAsync(ChangeEntityType.FileReaction, query, new { userId, keyId }, at, session);
        }

        /// <inheritdoc />
        public async Task UpsertReplicatedAsync(FileReactionRecord reaction, string action, DateTimeOffset at, IDbSession session)
        {
            await session.Connection.ExecuteAsync(UpsertReplicatedSql, Parameters(reaction), transaction: session.Transaction);
            await _changeLog.AppendAsync(ChangeEntityType.FileReaction, reaction.Id, action, reaction, at, session);
        }

        /// <inheritdoc />
        public async Task<bool> DeleteByIdAsync(Guid id, DateTimeOffset at, IDbSession session)
        {
            string query = $"DELETE FROM file_reaction WHERE id = @{nameof(id)}";
            return await _changeLog.DeleteAndLogAsync(ChangeEntityType.FileReaction, query, new { id }, at, session) > 0;
        }

        private static async Task<IReadOnlyList<FileReactionRecord>> GetOfFilesAsync(IReadOnlyCollection<Guid> fileIds, IDbSession session)
        {
            string fileIdsJson = GuidTypeHandler.ToJsonArray(fileIds);
            string query = $@"
                SELECT {SelectColumns} FROM file_reaction
                WHERE file_id IN (SELECT value FROM json_each(@{nameof(fileIdsJson)}))
                ORDER BY file_id, id";

            IEnumerable<FileReactionEntity> entities = await session.Connection.QueryAsync<FileReactionEntity>(
                query, new { fileIdsJson }, transaction: session.Transaction);

            return entities.Select(entity => entity.ToDomain()).ToList();
        }

        private static object Parameters(FileReactionRecord reaction)
        {
            CallerColumns reactor = CallerColumns.Of(reaction.Reactor);
            return new
            {
                reaction.Id,
                reaction.FileId,
                reactor.UserId,
                ShelfKeyId = reactor.KeyId,
                Reaction = FileReactions.NameOf(reaction.Reaction),
                reaction.CreatedAt,
            };
        }

        internal sealed class FileReactionEntity
        {
            public Guid Id { get; set; }
            public Guid FileId { get; set; }
            public Guid? UserId { get; set; }
            public Guid? ShelfKeyId { get; set; }
            public string Reaction { get; set; } = string.Empty;
            public DateTimeOffset CreatedAt { get; set; }
            public string ReactorName { get; set; } = string.Empty;

            public FileReactionRecord ToDomain()
            {
                return new FileReactionRecord
                {
                    Id = Id,
                    FileId = FileId,
                    Reactor = new CallerColumns(UserId, ShelfKeyId, null).ToReference(),
                    Reaction = FileReactions.Parse(Reaction),
                    CreatedAt = CreatedAt,
                };
            }
        }

        internal sealed class CountEntity
        {
            public Guid FileId { get; set; }
            public string Reaction { get; set; } = string.Empty;
            public int Count { get; set; }
            public bool Mine { get; set; }
        }
    }
}
