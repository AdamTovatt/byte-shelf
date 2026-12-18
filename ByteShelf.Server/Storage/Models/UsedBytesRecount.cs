namespace ByteShelf.Server.Storage.Models
{
    /// <summary>
    /// A shelf's used bytes as its row keeps them and as its file rows count them, read together
    /// (<see cref="Repositories.IShelfRepository.RecountUsedBytesAsync"/>).
    /// </summary>
    public sealed record UsedBytesRecount(Guid ShelfId, long KeptBytes, long RecountedBytes)
    {
        /// <summary>What the kept number lacks, below 0 where it counts too much; 0 while the triggers keep it.</summary>
        public long Difference => RecountedBytes - KeptBytes;
    }
}
