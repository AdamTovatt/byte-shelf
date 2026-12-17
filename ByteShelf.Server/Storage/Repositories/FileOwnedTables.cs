using ByteShelf.Server.ChangeLog.Models;
using ByteShelf.Server.Metadata.Repositories;
using ByteShelf.Server.Reactions.Repositories;
using EasyReasy.Database;

namespace ByteShelf.Server.Storage.Repositories
{
    /// <summary>
    /// Every table of rows a file owns (<see cref="IFileOwnedRows"/>), kept in step with the file: <see cref="FileRepository"/>
    /// calls it wherever a write of its stores a file over another, swaps its contents or restores it, so no write of
    /// files can leave a table out. Each change is made in the caller's transaction and logged. Made only by
    /// <see cref="Create"/>, the one list of the tables, which the server's container and a backup's database both use.
    /// </summary>
    public sealed class FileOwnedTables
    {
        private readonly IReadOnlyList<IFileOwnedRows> _tables;

        private FileOwnedTables(IReadOnlyList<IFileOwnedRows> tables)
        {
            _tables = tables;
        }

        /// <summary>
        /// Every table a file owns, from the repositories over one database: one for each type
        /// <see cref="ChangeEntityType.Owned"/> says a file owns, which a test holds it to.
        /// </summary>
        public static FileOwnedTables Create(IFilePluginMetadataRepository filePluginMetadata, IFileReactionRepository reactions)
        {
            return new FileOwnedTables([filePluginMetadata, reactions]);
        }

        /// <summary>The tables' entity types, for checking that every type a file owns has one.</summary>
        public IReadOnlyList<string> EntityTypes => _tables.Select(table => table.EntityType).ToList();

        /// <summary>The file <paramref name="fileId"/>, just added, was stored over <paramref name="replacedFileId"/>: a new version of a file is still that file, so it keeps the rows the other owns.</summary>
        public async Task StoredOverAsync(Guid replacedFileId, Guid fileId, DateTimeOffset at, IDbSession session)
        {
            foreach (IFileOwnedRows table in _tables)
            {
                await table.CopyAsync(replacedFileId, fileId, at, session);
            }
        }

        /// <summary>
        /// The files <paramref name="fileIds"/> were swapped or restored, and logged so: the rows they own are logged
        /// again after them. A replica that had not fetched a file's old contents passed over the file until now, and
        /// one may have purged a restored file from its own trash since, its rows with it.
        /// </summary>
        public async Task LogAgainAsync(IReadOnlyCollection<Guid> fileIds, DateTimeOffset at, IDbSession session)
        {
            foreach (IFileOwnedRows table in _tables)
            {
                await table.LogAgainAsync(fileIds, at, session);
            }
        }
    }
}
