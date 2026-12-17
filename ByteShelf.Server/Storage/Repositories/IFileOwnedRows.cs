using EasyReasy.Database;

namespace ByteShelf.Server.Storage.Repositories
{
    /// <summary>
    /// A table of rows that go with their file's (<see cref="ChangeLog.Models.ChangeEntityType.Owned"/>), such as what a
    /// plugin keeps about a file or the reactions to it: what every one of them does when its file is stored over,
    /// swapped or restored. <see cref="FileOwnedTables"/> asks each in turn, so a kind of row a file owns is kept in step
    /// with its file by being one of these, and every owned type has one (a test checks).
    /// </summary>
    public interface IFileOwnedRows
    {
        /// <summary>The rows' entity type, as <see cref="ChangeLog.Models.ChangeEntityType.Owned"/> names it.</summary>
        string EntityType { get; }

        /// <summary>
        /// Gives the file <paramref name="toFileId"/>, just stored over <paramref name="fromFileId"/> and with none of
        /// its own yet, a copy of each of the other's rows: a new version of a file is still that file.
        /// </summary>
        Task CopyAsync(Guid fromFileId, Guid toFileId, DateTimeOffset at, IDbSession session);

        /// <summary>
        /// Logs every row of the files <paramref name="fileIds"/> again, as it stands, so that they follow the files'
        /// newest entries: for a replica that passed over a file, or purged it from its own trash, and its rows with it.
        /// </summary>
        Task LogAgainAsync(IReadOnlyCollection<Guid> fileIds, DateTimeOffset at, IDbSession session);
    }
}
