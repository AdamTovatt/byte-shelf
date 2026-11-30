using System.Text.Json.Serialization;

namespace ByteShelfCommon
{
    /// <summary>
    /// A link on a shelf that has not run out or been revoked, as listed: a <see cref="ShareLinkListing"/> or an
    /// <see cref="UploadLinkListing"/>, told apart by <c>kind</c>. Never its URL, which only its maker was given.
    /// </summary>
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
    [JsonDerivedType(typeof(ShareLinkListing), "share")]
    [JsonDerivedType(typeof(UploadLinkListing), "upload")]
    public abstract class ShelfLink
    {
        private protected ShelfLink()
        {
        }

        /// <summary>The link's id, which revokes it.</summary>
        public required Guid Id { get; init; }

        /// <summary>Who made the link, whose access it works with.</summary>
        public required LinkMaker CreatedBy { get; init; }

        /// <summary>When the link was made.</summary>
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>When the link stops working.</summary>
        public required DateTimeOffset ExpiresAt { get; init; }
    }

    /// <summary>A link that shares a file or a folder (a <see cref="ShareLink"/>), as listed.</summary>
    public sealed class ShareLinkListing : ShelfLink
    {
        /// <summary>Whether it shares a file or a folder.</summary>
        public required SharedEntryKind Entry { get; init; }

        /// <summary>The file's or the folder's id.</summary>
        public required Guid EntryId { get; init; }

        /// <summary>What it answers when opened.</summary>
        public required ShareOpens Opens { get; init; }

        /// <summary>The file or folder as it is now; null while it is in the trash, where the link does not reach it.</summary>
        public required string? Path { get; init; }
    }

    /// <summary>A link that stores one file at a path (an <see cref="UploadLink"/>), as listed.</summary>
    public sealed class UploadLinkListing : ShelfLink
    {
        /// <summary>Where it stores its file.</summary>
        public required string Path { get; init; }

        /// <summary>Whether it replaces a file already at <see cref="Path"/>.</summary>
        public required bool Overwrite { get; init; }

        /// <summary>The description it stores its file with; null for none.</summary>
        public required string? Description { get; init; }
    }
}
