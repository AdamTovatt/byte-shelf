using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Metadata.Repositories;
using ByteShelf.Server.Reactions.Repositories;
using ByteShelf.Server.Storage.Models;
using ByteShelfCommon;
using EasyReasy.Database;

namespace ByteShelf.Server.Storage.Services
{
    /// <summary>
    /// Files as listings give them: with the values of the fields plugins declare for listings and the reactions to
    /// them as the reader sees them, each read in one query, and the derived files there are of them.
    /// </summary>
    public class ListedFiles
    {
        private readonly IPluginFieldValueRepository _fieldValues;
        private readonly IFileReactionRepository _reactions;
        private readonly IDerivedListing _derived;

        public ListedFiles(IPluginFieldValueRepository fieldValues, IFileReactionRepository reactions, IDerivedListing derived)
        {
            _fieldValues = fieldValues;
            _reactions = reactions;
            _derived = derived;
        }

        /// <summary>One file's own record: as listings give it, but for the fields.</summary>
        /// <param name="reader">Who reads it, whose own reactions are marked.</param>
        public async Task<ShelfFile> RecordOfAsync(FileRecord file, string directoryPath, ShelfCallerReference reader, IDbSession? session = null)
        {
            IReadOnlyDictionary<Guid, IReadOnlyList<ReactionCount>> reactions = await _reactions.GetCountsAsync([file.Id], reader, session);
            return StorageContracts.ToShelfFile(file, directoryPath, derived: _derived.Of(file), reactions: reactions.GetValueOrDefault(file.Id));
        }

        /// <param name="rows">Each file with its full path.</param>
        /// <param name="reader">Who reads them, whose own reactions are marked.</param>
        public async Task<IReadOnlyList<ShelfFile>> OfAsync(IReadOnlyList<(FileRecord File, string Path)> rows, ShelfCallerReference reader, IDbSession? session = null)
        {
            IReadOnlyList<FileRecord> files = rows.Select(row => row.File).ToList();
            IReadOnlyDictionary<Guid, ListedFields> fields = await _fieldValues.GetListedAsync(files, session);
            IReadOnlyDictionary<Guid, IReadOnlyList<ReactionCount>> reactions =
                await _reactions.GetCountsAsync(files.Select(file => file.Id).ToList(), reader, session);

            return rows
                .Select(row => StorageContracts.ToShelfFile(
                    row.File,
                    ShelfPath.GetParent(row.Path),
                    fields.GetValueOrDefault(row.File.Id),
                    _derived.Of(row.File),
                    reactions.GetValueOrDefault(row.File.Id)))
                .ToList();
        }
    }
}
