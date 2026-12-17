using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Storage.Models;
using ByteShelfCommon;
using EasyReasy.Database;

namespace ByteShelf.Server.Storage.Repositories
{
    /// <summary>The <c>file</c> table. Every write logs the change in the caller's transaction.</summary>
    public interface IFileRepository
    {
        /// <summary>The file with <paramref name="id"/>, live or in the trash.</summary>
        Task<FileRecord?> GetByIdAsync(Guid id, IDbSession? session = null);

        /// <summary>The shelf of each of the files <paramref name="ids"/> there is, live or in the trash, by the file's id.</summary>
        Task<IReadOnlyDictionary<Guid, Guid>> GetShelfIdsAsync(IReadOnlyCollection<Guid> ids, IDbSession? session = null);

        /// <summary>The live file called <paramref name="name"/> directly inside <paramref name="directoryId"/>.</summary>
        Task<FileRecord?> GetLiveByNameAsync(Guid directoryId, string name, IDbSession? session = null);

        /// <summary>The live files directly inside <paramref name="directoryId"/>, by name.</summary>
        Task<IReadOnlyList<FileRecord>> GetLiveInDirectoryAsync(Guid directoryId, IDbSession? session = null);

        /// <summary>Adds a file, which keeps what plugins keep about the file <paramref name="replacedId"/> it was stored over, null for none.</summary>
        Task InsertAsync(FileRecord file, Guid? replacedId, IContentsSession session);

        /// <summary>Moves a live file to the trash under <paramref name="deletionId"/>. False when it is not live.</summary>
        Task<bool> SoftDeleteAsync(Guid id, Guid deletionId, DateTimeOffset deletedAt, IDbSession session);

        /// <summary>
        /// Moves every live file directly in one of <paramref name="directoryIds"/> to the trash under
        /// <paramref name="deletionId"/>; answers how many. The ids come from
        /// <see cref="IDirectoryRepository.SoftDeleteSubtreeAsync"/>.
        /// </summary>
        Task<int> SoftDeleteInDirectoriesAsync(IReadOnlyList<Guid> directoryIds, Guid deletionId, DateTimeOffset deletedAt, IDbSession session);

        /// <summary>Puts a live file in <paramref name="directoryId"/> as <paramref name="name"/>; null when it is not live.</summary>
        Task<FileRecord?> MoveAsync(Guid id, Guid directoryId, string name, DateTimeOffset movedAt, IDbSession session);

        /// <summary>Sets a live file's description, null for none; null when the file is not live.</summary>
        Task<FileRecord?> SetDescriptionAsync(Guid id, string? description, DateTimeOffset at, IDbSession session);

        /// <summary>
        /// Points a live file at other contents in place, keeping its id, name, type and description, while
        /// its contents are still <paramref name="expectedSha256"/>; null when it is not live or they are
        /// not. Logged as <see cref="ChangeLog.Models.ChangeAction.Swapped"/>, after what was read from the old
        /// contents was removed and before what plugins keep about the file is logged again. Removing the old
        /// object is the caller's, once this commits (<see cref="IContentsSession"/>).
        /// </summary>
        Task<FileRecord?> SwapContentAsync(Guid id, string expectedSha256, string sha256, long sizeBytes, bool encrypted, DateTimeOffset at, IContentsSession session);

        /// <summary>
        /// The live files under <paramref name="directoryId"/>, at any depth, that match the criteria of
        /// <paramref name="search"/> (normalized), by full path, each with that path; at most
        /// <paramref name="maxRows"/> of them, which the caller sets one past the page so it can tell
        /// whether another follows. <paramref name="directoryPath"/> is the directory's own path, and
        /// <paramref name="searcher"/> who asks, whose own reactions a criterion may ask for.
        /// </summary>
        Task<IReadOnlyList<(FileRecord File, string Path)>> SearchAsync(Guid directoryId, string directoryPath, FileSearch search, ShelfCallerReference searcher, int maxRows, IDbSession? session = null);

        /// <summary>
        /// Every file, each with its full path, of the first <paramref name="maxGroups"/> groups of
        /// duplicates after <paramref name="search"/>'s cursor that <see cref="DuplicateSearch"/>
        /// describes (normalized; its limit aside): the live plain, non-empty files under the directory
        /// that meet its criteria and share a SHA-256, in the order <see cref="DuplicateSearchResults"/>
        /// pages groups.
        /// </summary>
        Task<IReadOnlyList<(FileRecord File, string Path)>> FindDuplicatesAsync(Guid directoryId, string directoryPath, DuplicateSearch search, ShelfCallerReference searcher, int maxGroups, IDbSession? session = null);

        /// <summary>
        /// The live files under <paramref name="directoryId"/>, down to <paramref name="maxDepth"/> levels
        /// when set (1: only those directly in it), whose full path comes after <paramref name="after"/>;
        /// by full path, each with that path, at most <paramref name="maxRows"/> of them.
        /// <paramref name="directoryPath"/> is the directory's own path.
        /// </summary>
        Task<IReadOnlyList<(FileRecord File, string Path)>> GetLiveSubtreeAsync(Guid directoryId, string directoryPath, int? maxDepth, string? after, int maxRows, IDbSession? session = null);

        /// <summary>
        /// The files deletion <paramref name="deletionId"/> removed, from <paramref name="containerId"/>
        /// (at <paramref name="containerPath"/>) or the directories it removed under it, at
        /// <paramref name="under"/> or below it when set, whose path as it was comes after
        /// <paramref name="after"/>; by that path, each with it, at most <paramref name="maxRows"/> of them.
        /// </summary>
        Task<IReadOnlyList<(FileRecord File, string Path)>> GetDeletionSubtreeAsync(Guid containerId, string containerPath, Guid deletionId, string? under, string? after, int maxRows, IDbSession? session = null);

        /// <summary>Whether a deletion holds any file that is not encrypted.</summary>
        Task<bool> DeletionHoldsPlainFileAsync(Guid deletionId, IDbSession? session = null);

        /// <summary>Brings back every file of a deletion; answers how many. Logged, and then what plugins keep about them again.</summary>
        Task<int> RestoreDeletionAsync(Guid deletionId, DateTimeOffset restoredAt, IDbSession session);

        /// <summary>
        /// Gives every file in the shelf's trash the deletion time <paramref name="deletedAt"/>, one past
        /// any restore window, so none of them is listed or restored again and the purge of expired rows
        /// takes them; answers how many. Not logged, unlike every other write: the log already holds them
        /// as deleted, and their purge is logged. A replica keeps what it follows in its own trash for its
        /// own window, which this must not cut short.
        /// </summary>
        Task<int> ExpireTrashAsync(Guid shelfId, DateTimeOffset deletedAt, IDbSession session);

        /// <summary>
        /// Files deleted before <paramref name="deletedBefore"/>, on the shelf <paramref name="shelfId"/> or
        /// any shelf when it is null, but none holding any of <paramref name="skippedContents"/>, oldest first, at
        /// most <paramref name="limit"/>.
        /// </summary>
        Task<IReadOnlyList<FileRecord>> GetTrashedBeforeAsync(DateTimeOffset deletedBefore, Guid? shelfId, IReadOnlyCollection<string> skippedContents, int limit, IDbSession? session = null);

        /// <summary>Removes a trashed file's row for good, releasing its contents. False when it is not in the trash.</summary>
        Task<bool> PurgeAsync(Guid id, DateTimeOffset purgedAt, IContentsSession session);

        /// <summary>Whether any row, live or trashed, points at the object <paramref name="sha256"/>.</summary>
        Task<bool> IsObjectReferencedAsync(string sha256, IDbSession? session = null);

        /// <summary>The SHA-256 of every object a row points at, live or trashed, each once, in order.</summary>
        Task<IReadOnlyList<string>> GetReferencedObjectsAsync(IDbSession? session = null);

        /// <summary>The live files pointing at the object <paramref name="sha256"/>.</summary>
        Task<IReadOnlyList<FileRecord>> GetLiveWithObjectAsync(string sha256, IDbSession? session = null);

        /// <summary>How many rows, live or trashed, of each shelf point at the object <paramref name="sha256"/>.</summary>
        Task<IReadOnlyDictionary<Guid, int>> CountByShelfWithObjectAsync(string sha256, IDbSession? session = null);

        /// <summary>
        /// Removes every row, live or trashed, pointing at the object <paramref name="sha256"/>, each logged
        /// as purged; answers how many. For a backup whose object the server purged meanwhile.
        /// </summary>
        Task<int> PurgeAllWithObjectAsync(string sha256, DateTimeOffset purgedAt, IDbSession session);

        /// <summary>
        /// Writes a file as a primary's change log holds it, logged as <paramref name="action"/>. A
        /// different live file at the same place is moved to the trash first, as
        /// <paramref name="displacedDeletionId"/>; the log brings it back where it belongs if it still exists.
        /// </summary>
        Task UpsertReplicatedAsync(FileRecord file, string action, Guid displacedDeletionId, DateTimeOffset at, IContentsSession session);

        /// <summary>Removes every file of a shelf, trash included, releasing their contents, for removing the shelf.</summary>
        Task PurgeForShelfAsync(Guid shelfId, DateTimeOffset purgedAt, IContentsSession session);
    }
}
