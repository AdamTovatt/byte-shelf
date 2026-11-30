using ByteShelfCommon;

namespace ByteShelf.Server.Shares.Models
{
    /// <summary>What a share link that opens as a page shares, as its page first shows it.</summary>
    public sealed class Share
    {
        /// <summary>Whether it is a file or a folder.</summary>
        public required SharedEntryKind Entry { get; init; }

        /// <summary>The file's or folder's name; "Shared folder" for a shelf's root, which never shows the shelf's name.</summary>
        public required string Name { get; init; }

        /// <summary>When the link stops working.</summary>
        public required DateTimeOffset ExpiresAt { get; init; }

        /// <summary>The shared file; null for a folder, whose listing is read by path.</summary>
        public SharedFile? File { get; init; }
    }
}
