using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Links.Models;
using EasyReasy.Database;

namespace ByteShelf.Server.Links.Repositories
{
    /// <summary>
    /// The <c>shelf_link</c> table: this server's own links, which the change log leaves out. A link past
    /// its expiry is never answered, though its row stays until <see cref="DeleteExpiredAsync"/>.
    /// </summary>
    public interface ILinkRepository
    {
        /// <summary>Stores a link with the hash of its code (<c>LinkCodes</c>), the only form of the code that is kept.</summary>
        Task InsertAsync(StoredLink link, byte[] codeHash, IDbSession? session = null);

        /// <summary>The link whose code has <paramref name="codeHash"/>, of any kind, unless it has run out by <paramref name="now"/> or is gone.</summary>
        Task<StoredLink?> GetLiveByCodeHashAsync(byte[] codeHash, DateTimeOffset now, IDbSession? session = null);

        /// <summary>
        /// The shelf's links that have not run out by <paramref name="now"/>, newest first: every one, or
        /// only those <paramref name="madeBy"/> made when it is given.
        /// </summary>
        Task<IReadOnlyList<ListedLink>> GetLiveForShelfAsync(Guid shelfId, ShelfCallerReference? madeBy, DateTimeOffset now, IDbSession? session = null);

        /// <summary>
        /// Removes one of the shelf's links, which then stops working: any, or only one
        /// <paramref name="madeBy"/> made when it is given. False when there is no such link.
        /// </summary>
        Task<bool> DeleteAsync(Guid shelfId, Guid id, ShelfCallerReference? madeBy, IDbSession? session = null);

        /// <summary>Removes every link <paramref name="madeBy"/> made, on every shelf, for a maker that has ended without its row going.</summary>
        Task DeleteMadeByAsync(ShelfCallerReference madeBy, IDbSession? session = null);

        /// <summary>Removes the links that have run out by <paramref name="now"/>; answers how many.</summary>
        Task<int> DeleteExpiredAsync(DateTimeOffset now, IDbSession? session = null);
    }
}
