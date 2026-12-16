using ByteShelfCommon;

namespace ByteShelf.Server.Connections.Models
{
    /// <summary>
    /// What the consent page posts to approve a connection (the body of
    /// <c>POST /oauth/authorize/requests/{request}/approve</c>): the shelves the app may reach, each with the
    /// most it may do there. Untrusted input, checked by <see cref="Services.ConnectionGrantHandler"/>.
    /// </summary>
    public sealed class ConnectionApproval
    {
        public List<ConnectionShelfChoice>? Shelves { get; init; }
    }

    /// <summary>One shelf picked on the consent page, and the most the app may do there.</summary>
    public sealed class ConnectionShelfChoice
    {
        public Guid ShelfId { get; init; }

        public ShelfPermission Permission { get; init; }
    }
}
