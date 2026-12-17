using EasyReasy.Database;

namespace ByteShelf.Server.Storage.Repositories
{
    /// <summary>
    /// Every table of rows a file owns (<see cref="IFileOwnedRows"/>), kept in step with the file: <see cref="FileRepository"/>
    /// calls it wherever a write of its stores a file over another, swaps its contents or restores it, so no write of
    /// files can leave a table out. Each change is made in the caller's transaction and logged.
    /// </summary>
    public sealed class FileOwnedTables
    {
        private readonly IReadOnlyList<IFileOwnedRows> _tables;

        public FileOwnedTables(IEnumerable<IFileOwnedRows> tables)
        {
            _tables = tables.ToList();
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
