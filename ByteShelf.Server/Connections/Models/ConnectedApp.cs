using ByteShelfCommon;

namespace ByteShelf.Server.Connections.Models
{
    /// <summary>One of the signed-in user's connections that works, as their Connected apps list shows it.</summary>
    public sealed class ConnectedApp
    {
        public required Guid Id { get; init; }

        /// <summary>The app's name as shown when the user approved it.</summary>
        public required string Name { get; init; }

        /// <summary>The OAuth client id it was approved for: for most MCP clients, the URL of its metadata document.</summary>
        public required string ClientId { get; init; }

        public required DateTimeOffset ApprovedAt { get; init; }

        /// <summary>When it last got tokens: at approval, then each time it renewed them.</summary>
        public required DateTimeOffset LastUsedAt { get; init; }

        /// <summary>The shelves it was given, by name, each with the most it may do there.</summary>
        public required IReadOnlyList<ConnectedAppShelf> Shelves { get; init; }
    }

    /// <summary>A shelf a connected app was given, with the most it may do there.</summary>
    public sealed class ConnectedAppShelf
    {
        public required string Shelf { get; init; }

        public required ShelfPermission Permission { get; init; }
    }
}
