using ByteShelf.Server.ChangeLog.Models;
using EasyReasy.Database;

namespace ByteShelf.Server.ChangeLog.Repositories
{
    public interface IChangeLogRepository
    {
        /// <summary>
        /// Records a change with the entity's whole state afterwards, or null once it is gone. Called by
        /// the repositories' own write methods with the session of the transaction that made the change,
        /// so a write and its entry commit or roll back together and no write path can leave one out.
        /// </summary>
        Task AppendAsync<TState>(string entityType, Guid entityId, string action, TState? state, DateTimeOffset at, IDbSession session)
            where TState : class;

        /// <summary>
        /// Runs <paramref name="deleteReturningIds"/>, a <c>DELETE</c> ending in <c>RETURNING id</c>, and
        /// logs every row it removed as purged, in the same transaction. Answers how many it removed.
        /// </summary>
        Task<int> DeleteAndLogAsync(string entityType, string deleteReturningIds, object parameters, DateTimeOffset at, IDbSession session);

        /// <summary>
        /// As <see cref="DeleteAndLogAsync"/>, logging each row removed as <see cref="ChangeAction.Released"/>: what
        /// was read from contents (<see cref="ChangeEntityType.ReadFromContents"/>) a file was swapped away from.
        /// </summary>
        Task<int> ReleaseAndLogAsync(string entityType, string deleteReturningIds, object parameters, DateTimeOffset at, IDbSession session);

        /// <summary>The entries after <paramref name="afterSequence"/>, oldest first, at most <paramref name="limit"/>.</summary>
        Task<IReadOnlyList<ChangeLogEntry>> GetAfterAsync(long afterSequence, int limit, IDbSession? session = null);

        /// <summary>The newest sequence number ever given, or 0 before the first entry; compaction never lowers it.</summary>
        Task<long> GetLatestSequenceAsync(IDbSession? session = null);

        /// <summary>A page of the entries after <paramref name="afterSequence"/>, read in the caller's transaction.</summary>
        Task<ChangeLogPage> GetPageAsync(long afterSequence, ChangeLogPageLimit limit, IDbSession session);

        /// <summary>
        /// A page of the newest entry of each entity after <paramref name="afterSequence"/>, read in the
        /// caller's transaction: a whole copy of the state, page by page. An entity that no longer
        /// exists comes as its removal (null payload), so a reader that copied it on an earlier page,
        /// before it was removed, drops it; compaction drops old removals, so a copy from the start
        /// meets only recent ones.
        /// </summary>
        Task<ChangeLogPage> GetLatestStatesPageAsync(long afterSequence, ChangeLogPageLimit limit, IDbSession session);

        /// <summary>
        /// Compacts the log as of <paramref name="now"/> by <see cref="ChangeLogRetention"/>: drops the entries
        /// older than <see cref="ChangeLogRetention.Entries"/> that a newer entry for the same entity supersedes,
        /// removals that old, and those of rows that went with their owner unlogged
        /// (<see cref="ChangeEntityType.Owned"/>), and what tells of plain contents a file was encrypted away from
        /// once <see cref="ChangeLogRetention.PlainTraces"/> has passed. In <paramref name="session"/>'s
        /// transaction, recording the highest sequence dropped. Answers how many were dropped.
        /// </summary>
        Task<int> CompactAsync(DateTimeOffset now, IDbSession session);

        /// <summary>
        /// The highest sequence compaction dropped. A follower behind it cannot replay the log: it may miss
        /// a removal, or meet a row before the only entry left for the parent it names.
        /// </summary>
        Task<long> GetPrunedThroughAsync(IDbSession? session = null);

        /// <summary>
        /// The newest state logged of each of the entities <paramref name="entityIds"/> of <paramref name="entityType"/>,
        /// by id, its entry's payload: for one that is gone, its last state before it went, until compaction drops that.
        /// One with no state left in the log is not among them.
        /// </summary>
        Task<IReadOnlyDictionary<Guid, string>> GetLastStatesAsync(string entityType, IReadOnlyCollection<Guid> entityIds, IDbSession? session = null);

        /// <summary>The entry numbered <paramref name="sequence"/>, or null when there is none (never made, or dropped).</summary>
        Task<ChangeLogEntry?> GetBySequenceAsync(long sequence, IDbSession? session = null);
    }
}
