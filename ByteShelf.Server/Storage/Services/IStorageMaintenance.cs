using ByteShelf.Server.Storage.Models;

namespace ByteShelf.Server.Storage.Services
{
    /// <summary>The cleanup that keeps the root holding only what the database points at, and shelves' usage counted right.</summary>
    public interface IStorageMaintenance
    {
        /// <summary>
        /// One pass: removes uploads with no activity for the abandoned-upload age, single-PUT uploads
        /// started before <paramref name="processStartedAt"/> (their request did not survive the restart),
        /// staging entries with no upload, the trash past its restore window, objects no row points at,
        /// and links that have run out, then corrects each shelf whose kept used bytes differ from a count
        /// of its file rows.
        /// </summary>
        Task<StorageMaintenanceSummary> RunAsync(DateTimeOffset processStartedAt, CancellationToken cancellationToken);
    }
}
