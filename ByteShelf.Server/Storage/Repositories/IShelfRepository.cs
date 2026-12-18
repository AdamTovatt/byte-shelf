using ByteShelf.Server.Storage.Models;
using EasyReasy.Database;

namespace ByteShelf.Server.Storage.Repositories
{
    public interface IShelfRepository
    {
        Task<Shelf?> GetByIdAsync(Guid id, IDbSession? session = null);

        Task<Shelf?> GetByNameAsync(string name, IDbSession? session = null);

        Task<IReadOnlyList<Shelf>> GetAllAsync(IDbSession? session = null);

        /// <summary>Inserts a shelf row and logs it. False when the name is taken.</summary>
        Task<bool> TryInsertAsync(Shelf shelf, IDbSession session);

        /// <summary>Replaces a shelf's name, quota and update time, and logs it. False when the name is taken.</summary>
        Task<bool> TryUpdateAsync(Shelf shelf, IDbSession session);

        /// <summary>Whether the shelf holds nothing: no file (trash included), no directory but its root, no upload.</summary>
        Task<bool> IsEmptyAsync(Guid shelfId, IDbSession? session = null);

        /// <summary>Removes an empty shelf's row and logs it. Remove its root directory first.</summary>
        Task DeleteAsync(Guid shelfId, DateTimeOffset deletedAt, IDbSession session);

        /// <summary>
        /// What counts against the shelf's quota right now and how many live files it holds, a count that visits every file
        /// row of the shelf: for showing a shelf, read outside a write transaction. The quota check reads
        /// <see cref="GetChargedBytesAsync"/>.
        /// </summary>
        Task<ShelfUsage> GetUsageAsync(Guid shelfId, IDbSession? session = null);

        /// <summary>
        /// The bytes that count against the shelf's quota right now (<see cref="ShelfUsage.TotalBytes"/>): its used bytes as
        /// its row keeps them and what its uploads in progress reserve, without counting anything else, for the quota check
        /// in a write transaction.
        /// </summary>
        Task<long> GetChargedBytesAsync(Guid shelfId, IDbSession? session = null);

        /// <summary>
        /// Whether every shelf with a quota that has a file row holding the contents, live or in the trash, would be within it
        /// with <paramref name="moreBytesPerRow"/> more for each such row, as a derived file of them counts. Asked in the
        /// write transaction that adds them, two adding at once cannot both take the last of the room.
        /// </summary>
        Task<bool> HasRoomForMoreOfAsync(string sha256, long moreBytesPerRow, IDbSession? session = null);

        /// <summary>The room each shelf with a quota has left of it now, to ask of many contents as <see cref="HasRoomForMoreOfAsync"/> does.</summary>
        Task<MeasuredRoom> MeasureRoomAsync(IDbSession? session = null);

        /// <summary>
        /// Every shelf's used bytes as its row keeps them, beside a count of them from its file rows (the view
        /// <c>shelf_used_bytes_recount</c>, which the triggers that keep them answer to), both from one snapshot: what
        /// maintenance corrects the kept number by (<see cref="CorrectUsedBytesAsync"/>). It sums every shelf, so read it
        /// outside a write transaction, where it holds no lock.
        /// </summary>
        Task<IReadOnlyList<UsedBytesRecount>> RecountUsedBytesAsync(IDbSession? session = null);

        /// <summary>
        /// Adds <paramref name="difference"/> to the shelf's kept used bytes. Only the difference a recount found, so what
        /// the triggers counted since it was read stays counted.
        /// </summary>
        Task CorrectUsedBytesAsync(Guid shelfId, long difference, IDbSession? session = null);

        /// <summary>
        /// Writes a shelf as a primary's change log holds it, logged as <paramref name="action"/>. A
        /// different shelf with the same name has it set aside first; the log gives it its own back.
        /// </summary>
        Task UpsertReplicatedAsync(Shelf shelf, string action, DateTimeOffset at, IDbSession session);
    }
}
