using System.Text.Json.Serialization;
using ByteShelfCommon;
using ByteShelfCommon.Serialization;

namespace ByteShelf.Server.Shares.Models
{
    /// <summary>
    /// A file a share link reaches, as its page shows it: nothing of the shelf it is on, and its path from
    /// what the link shares, never from the shelf's root.
    /// </summary>
    public sealed class SharedFile
    {
        /// <summary>The file's id, which names it in the link's other reads as its path does.</summary>
        public required Guid Id { get; init; }

        public required string Name { get; init; }

        /// <summary>
        /// Its path below the shared folder, as <c>/photos/a.jpg</c>, or <c>/</c> and its name for a shared file.
        /// </summary>
        public required string Path { get; init; }

        public required string ContentType { get; init; }

        public required long SizeBytes { get; init; }

        /// <summary>The lowercase hex SHA-256 of the contents, which their ETag carries too.</summary>
        public required string Sha256 { get; init; }

        public required DateTimeOffset UpdatedAt { get; init; }

        /// <summary>The kinds of derived files there are of the contents, as <see cref="ShelfFile.Derived"/>; null for none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        [JsonConverter(typeof(KnownEnumKeysConverter<DerivedKind>))]
        public IReadOnlyDictionary<DerivedKind, string>? Derived { get; init; }
    }
}
