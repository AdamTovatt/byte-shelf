namespace ByteShelfCommon
{
    /// <summary>
    /// A link on a shelf that has not run out or been revoked, as listed: never its URL, which only its
    /// maker was given.
    /// </summary>
    public sealed class ShelfLink
    {
        /// <summary>The link's id, which revokes it.</summary>
        public required Guid Id { get; init; }

        /// <summary>Whether the link shares a file or a folder, or stores a file.</summary>
        public required ShelfLinkKind Kind { get; init; }

        /// <summary>Whether a share link shares a file or a folder; null for an upload link.</summary>
        public SharedEntryKind? Entry { get; init; }

        /// <summary>What a share link answers when opened; null for an upload link.</summary>
        public ShareOpens? Opens { get; init; }

        /// <summary>
        /// A share link's file or folder as it is now, null while it is in the trash; an upload link's
        /// place to store at.
        /// </summary>
        public string? Path { get; init; }

        /// <summary>The file a share link shares; null for a folder link and an upload link.</summary>
        public Guid? FileId { get; init; }

        /// <summary>The folder a share link shares; null for a file link and an upload link.</summary>
        public Guid? DirectoryId { get; init; }

        /// <summary>Whether an upload link replaces a file already at <see cref="Path"/>; false for a share link.</summary>
        public required bool Overwrite { get; init; }

        /// <summary>The description an upload link stores its file with; null for none, and for a share link.</summary>
        public string? Description { get; init; }

        /// <summary>Who made the link, whose access it works with.</summary>
        public required LinkMaker CreatedBy { get; init; }

        /// <summary>When the link was made.</summary>
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>When the link stops working.</summary>
        public required DateTimeOffset ExpiresAt { get; init; }
    }
}
