using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Reactions.Models;
using ByteShelf.Server.Storage.Repositories;
using ByteShelfCommon;
using EasyReasy.Database;

namespace ByteShelf.Server.Reactions.Repositories
{
    /// <summary>
    /// The <c>file_reaction</c> table. Every write logs the change in the caller's transaction; a row's going with its
    /// file is the database's doing and is not logged (<see cref="ChangeLog.Models.ChangeEntityType.Owned"/>), and a
    /// row's going with its user or key is logged by <see cref="DeleteOfReactorAsync"/> first. No write touches the file's
    /// row, so reacting moves no <c>updatedAt</c>.
    /// </summary>
    public interface IFileReactionRepository : IFileOwnedRows
    {
        /// <summary>Each of the files' reactions, a kind at a time in the enum's order, with whether <paramref name="reader"/> gave it; a file with none is left out.</summary>
        Task<IReadOnlyDictionary<Guid, IReadOnlyList<ReactionCount>>> GetCountsAsync(IReadOnlyCollection<Guid> fileIds, ShelfCallerReference reader, IDbSession? session = null);

        /// <summary>A file's reactions with who gave them, by kind in the enum's order, then oldest first.</summary>
        Task<IReadOnlyList<NamedFileReaction>> GetOfFileAsync(Guid fileId, IDbSession? session = null);

        /// <summary>Gives a reaction, logged as added; false, changing nothing, when it is given already.</summary>
        /// <exception cref="System.Data.Common.DbException">There is no such file, user or key: the caller finds the file in the same transaction.</exception>
        Task<bool> AddAsync(FileReactionRecord reaction, IDbSession session);

        /// <summary>Removes the reactions a user or key gave, each logged as purged, before the user or key goes; answers how many.</summary>
        Task<int> DeleteOfReactorAsync(ShelfCallerReference reactor, DateTimeOffset at, IDbSession session);

        /// <summary>
        /// Writes a row as a primary's change log holds it, logged as <paramref name="action"/>. Its file, user or key may
        /// still be to come in the same transaction, whose foreign keys are then deferred.
        /// </summary>
        Task UpsertReplicatedAsync(FileReactionRecord reaction, string action, DateTimeOffset at, IDbSession session);

        /// <summary>Removes a row, logged as purged; false when there was none.</summary>
        Task<bool> DeleteByIdAsync(Guid id, DateTimeOffset at, IDbSession session);
    }
}
