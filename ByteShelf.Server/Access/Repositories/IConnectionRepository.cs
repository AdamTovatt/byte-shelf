using ByteShelf.Server.Access.Models;
using EasyReasy.Database;

namespace ByteShelf.Server.Access.Repositories
{
    /// <summary>
    /// The <c>connection</c> and <c>connection_shelf</c> tables. This server's own, like links: nothing is
    /// logged, and a connection goes with its user, a shelf grant with its shelf.
    /// </summary>
    public interface IConnectionRepository
    {
        /// <summary>The connection with its shelves, ended or not; null when there is none.</summary>
        Task<Connection?> GetAsync(Guid id, IDbSession? session = null);

        /// <summary>The connection approved on the authorization request with <paramref name="requestHash"/>, ended or not; null when there is none.</summary>
        Task<Connection?> GetByRequestAsync(string requestHash, IDbSession? session = null);

        /// <summary>The user's connections that work: not ended, and given tokens at least once. Newest first.</summary>
        Task<IReadOnlyList<Connection>> GetLiveForUserAsync(Guid userId, IDbSession? session = null);

        /// <summary>
        /// Stores a connection approved on the request with <paramref name="requestHash"/>, with its shelves.
        /// False, storing nothing, when a connection was approved on that request already.
        /// </summary>
        Task<bool> InsertAsync(Connection connection, string requestHash, IDbSession session);

        /// <summary>Ends the user's connection; false when they have no such connection that works.</summary>
        Task<bool> EndAsync(Guid id, Guid userId, DateTimeOffset endedAt, IDbSession? session = null);
    }
}
