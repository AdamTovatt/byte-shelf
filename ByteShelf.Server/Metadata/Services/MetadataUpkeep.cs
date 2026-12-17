using ByteShelf.Server.Metadata.Repositories;
using ByteShelf.Server.Storage.Repositories;
using EasyReasy.Database;

namespace ByteShelf.Server.Metadata.Services
{
    /// <summary>
    /// Keeps the metadata the server holds about files in step with the files: what was read from contents,
    /// whichever reader read it, never outlives their plaintext. The one place that knows every table of metadata;
    /// what plugins keep about a file goes with it as every row a file owns does (<see cref="FileOwnedTables"/>).
    /// <see cref="Storage.Repositories.FileRepository"/>
    /// calls it wherever a write of its needs that, so no write of files can leave it out. Each change is made in
    /// the caller's transaction and logged, and the log forgets readings that go
    /// (<see cref="ChangeLog.Models.ChangeEntityType.ForgetsEarlierStates"/>).
    /// </summary>
    public sealed class MetadataUpkeep
    {
        private readonly IObjectMetadataRepository _objectMetadata;
        private readonly IContentPluginMetadataRepository _contentPluginMetadata;
        private readonly IFilePluginMetadataRepository _filePluginMetadata;

        public MetadataUpkeep(
            IObjectMetadataRepository objectMetadata,
            IContentPluginMetadataRepository contentPluginMetadata,
            IFilePluginMetadataRepository filePluginMetadata)
        {
            _objectMetadata = objectMetadata;
            _contentPluginMetadata = contentPluginMetadata;
            _filePluginMetadata = filePluginMetadata;
        }

        /// <summary>
        /// Runs <paramref name="swap"/>, which swaps the contents <paramref name="sha256"/> of the file
        /// <paramref name="fileId"/> for others and logs it, between what it does to metadata.
        /// </summary>
        /// <remarks>
        /// Before it, what was read from the contents goes unless another plain file, live or in the trash,
        /// holds them, logged as released (<see cref="ChangeLog.Models.ChangeAction.Released"/>), so the log has
        /// the removals before the swap: a replica applies it a page at a time, and
        /// none it has applied may leave there what was read from plaintext the file no longer holds, whether
        /// or not it ever had those contents.
        /// </remarks>
        public async Task<TSwapped> AroundSwapAsync<TSwapped>(Guid fileId, string sha256, DateTimeOffset at, IDbSession session, Func<Task<TSwapped>> swap)
        {
            await _objectMetadata.ReleaseUnheldByOthersAsync(sha256, fileId, at, session);
            await _contentPluginMetadata.ReleaseUnheldByOthersAsync(sha256, fileId, at, session);

            return await swap();
        }

        /// <summary>
        /// Removes everything the plugin <paramref name="pluginId"/> keeps, installed or not: what its reader
        /// read, and its documents about files with their versions, which the log forgets too. Answers how many rows
        /// of each went.
        /// </summary>
        public async Task<(int Contents, int Files)> ForgetPluginAsync(string pluginId, DateTimeOffset at, IDbSession session)
        {
            return (await _contentPluginMetadata.DeleteOfPluginAsync(pluginId, at, session), await _filePluginMetadata.DeleteOfPluginAsync(pluginId, at, session));
        }

        /// <summary>Removes what was read from any contents no plain file row, live or in the trash, holds; answers how many rows went.</summary>
        public async Task<int> RemoveUnheldAsync(DateTimeOffset at, IDbSession session)
        {
            return await _objectMetadata.DeleteUnheldAsync(at, session)
                + await _contentPluginMetadata.DeleteUnheldAsync(at, session);
        }
    }
}
