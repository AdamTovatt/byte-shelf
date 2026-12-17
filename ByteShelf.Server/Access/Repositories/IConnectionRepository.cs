using ByteShelf.Server.Access.Models;
using EasyReasy.Database;

namespace ByteShelf.Server.Access.Repositories
{
    /// <summary>
    /// The <c>connection</c> and <c>connection_shelf</c> tables. This server's own, like links: nothing is
    /// logged, and a connection goes with its user, a shelf grant with its shelf. A connection that exists
    /// works; ending one deletes it.
    /// </summary>
    public interface IConnectionRepository
    {
        /// <summary>The connection with its shelves; null when there is none.</summary>
        Task<Connection?> GetAsync(Guid id, IDbSession? session = null);

        /// <summary>The connection approved on the authorization request with <paramref name="requestHash"/>; null when there is none.</summary>
        Task<Connection?> GetByRequestAsync(string requestHash, IDbSession? session = null);

        /// <summary>
        /// The user's connections approved with <paramref name="credentialStamp"/> and last given tokens at or
        /// after <paramref name="usedSince"/>. Newest first.
        /// </summary>
        Task<IReadOnlyList<UsedConnection>> GetUsedForUserAsync(Guid userId, string credentialStamp, DateTimeOffset usedSince, IDbSession? session = null);

        /// <summary>
        /// Stores a connection approved on the request with <paramref name="requestHash"/>, with its shelves.
        /// False, storing nothing, when a connection was approved on that request already.
        /// </summary>
        Task<bool> InsertAsync(Connection connection, string requestHash, IDbSession session);

        /// <summary>
        /// Deletes the user's connection, which takes its shelves, its codes and refresh tokens and the links it
        /// made with it (their references cascade); false when they have no such connection.
        /// </summary>
        Task<bool> DeleteAsync(Guid id, Guid userId, IDbSession? session = null);

        /// <summary>Deletes the connection, whoever's it is, as <see cref="DeleteAsync(Guid, Guid, IDbSession?)"/> does; nothing when there is none.</summary>
        Task DeleteAsync(Guid id, IDbSession? session = null);

        /// <summary>Records that the connection was given tokens at <paramref name="at"/>.</summary>
        Task MarkUsedAsync(Guid id, DateTimeOffset at, IDbSession session);

        /// <summary>
        /// Deletes the connections last given tokens at or before <paramref name="usedBefore"/>, and those never
        /// given any and approved before <paramref name="approvedBefore"/>.
        /// </summary>
        Task DeleteLapsedAsync(DateTimeOffset usedBefore, DateTimeOffset approvedBefore, IDbSession session);
    }
}
