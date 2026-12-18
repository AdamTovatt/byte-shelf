namespace ByteShelf.Server.Storage.Models
{
    /// <summary>What one maintenance pass removed, and how many shelves' kept used bytes it corrected.</summary>
    public record StorageMaintenanceSummary(int AbandonedUploads, int StrayStagingEntries, int PurgedFiles, int RemovedObjects, int ExpiredLinks, int CorrectedShelves);
}
