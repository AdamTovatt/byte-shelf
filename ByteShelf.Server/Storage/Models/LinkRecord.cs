using ByteShelf.Server.Access.Models;
using ByteShelfCommon;

namespace ByteShelf.Server.Storage.Models
{
    /// <summary>What a link reaches: a <see cref="ShareLinkTarget"/> or an <see cref="UploadLinkTarget"/>.</summary>
    public abstract record LinkTarget
    {
        private protected LinkTarget()
        {
        }

        public abstract ShelfLinkKind Kind { get; }
    }

    /// <summary>
    /// A share link's target: a <see cref="FileShareTarget"/> or a <see cref="FolderShareTarget"/>, and what
    /// the link answers when opened.
    /// </summary>
    public abstract record ShareLinkTarget : LinkTarget
    {
        private protected ShareLinkTarget()
        {
        }

        public sealed override ShelfLinkKind Kind => ShelfLinkKind.Share;

        public abstract SharedEntryKind Entry { get; }

        public abstract ShareOpens Opens { get; }
    }

    /// <summary>A share link to one file, by id, opening as a page or as the file itself.</summary>
    public sealed record FileShareTarget(Guid FileId, ShareOpens Opens) : ShareLinkTarget
    {
        public override SharedEntryKind Entry => SharedEntryKind.File;

        public override ShareOpens Opens { get; } = Opens;
    }

    /// <summary>A share link to a folder, by id, reaching what is under it each time; it always opens as a page.</summary>
    public sealed record FolderShareTarget(Guid DirectoryId) : ShareLinkTarget
    {
        public override SharedEntryKind Entry => SharedEntryKind.Folder;

        public override ShareOpens Opens => ShareOpens.Page;
    }

    /// <summary>An upload link's target: where it stores its one file, whether it replaces one there, and the description it stores.</summary>
    public sealed record UploadLinkTarget(string Path, bool Overwrite, string? Description) : LinkTarget
    {
        public override ShelfLinkKind Kind => ShelfLinkKind.Upload;
    }

    /// <summary>A <c>shelf_link</c> row: a link on a shelf, made by <see cref="CreatedBy"/>, whose access it works with.</summary>
    public sealed record LinkRecord
    {
        public required Guid Id { get; init; }
        public required Guid ShelfId { get; init; }
        public required LinkTarget Target { get; init; }
        public required ShelfCallerReference CreatedBy { get; init; }
        public required DateTimeOffset CreatedAt { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
    }

    /// <summary>
    /// A link as listed: its row, the name of the user or key that made it, and for a share link its
    /// file's or folder's path while that is live (null while it is in the trash, and for an upload link).
    /// </summary>
    public sealed record ListedLinkRecord(LinkRecord Link, string MakerName, string? LiveEntryPath);
}
