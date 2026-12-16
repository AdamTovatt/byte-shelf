using ByteShelfCommon;

namespace ByteShelf.Server.Access.Models
{
    /// <summary>
    /// A <c>connection</c> row with its <c>connection_shelf</c> rows: a program (an MCP client) a user
    /// approved through OAuth, acting as that user on the shelves they picked, each with the most it may
    /// do there. What it may do on a shelf is the lesser of that ceiling and the user's own access at the
    /// time (<see cref="Services.ShelfAccessResolver"/>). Kept on this server only, never replicated.
    /// </summary>
    public sealed class Connection
    {
        public required Guid Id { get; init; }

        /// <summary>The user it acts as.</summary>
        public required Guid UserId { get; init; }

        /// <summary>The OAuth client id it was approved for.</summary>
        public required string ClientId { get; init; }

        /// <summary>The client's name as shown at approval.</summary>
        public required string ClientName { get; init; }

        public required DateTimeOffset ApprovedAt { get; init; }

        /// <summary>
        /// When it last got tokens: when its authorization code was redeemed, then at each refresh. Null until
        /// it first got any, such as when the app never came back for them after the user approved it.
        /// </summary>
        public DateTimeOffset? LastUsedAt { get; init; }

        /// <summary>When its user ended it; null while it works.</summary>
        public DateTimeOffset? EndedAt { get; init; }

        /// <summary>The shelves it may reach, by shelf name, each with its ceiling.</summary>
        public required IReadOnlyList<ConnectionShelf> Shelves { get; init; }

        /// <summary>The most it may do on the shelf with <paramref name="shelfId"/>; null when it was not given that shelf.</summary>
        public ShelfPermission? CeilingOn(Guid shelfId)
        {
            return Shelves.FirstOrDefault(shelf => shelf.ShelfId == shelfId)?.Permission;
        }
    }

    /// <summary>One shelf a connection was given, by its id and its name when read, with the most it may do there.</summary>
    public sealed record ConnectionShelf(Guid ShelfId, string ShelfName, ShelfPermission Permission);
}
