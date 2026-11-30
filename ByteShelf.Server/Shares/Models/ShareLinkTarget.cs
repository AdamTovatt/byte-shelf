using ByteShelfCommon;

namespace ByteShelf.Server.Shares.Models
{
    /// <summary>
    /// A share link's target: a <see cref="FileShareTarget"/> or a <see cref="FolderShareTarget"/>, and what
    /// the link answers when opened.
    /// </summary>
    public abstract record ShareLinkTarget
    {
        private protected ShareLinkTarget()
        {
        }

        public abstract SharedEntryKind Entry { get; }

        /// <summary>The file's or the folder's id.</summary>
        public abstract Guid EntryId { get; }

        public abstract ShareOpens Opens { get; }
    }

    /// <summary>A share link to one file, by id, opening as a page or as the file itself.</summary>
    public sealed record FileShareTarget(Guid FileId, ShareOpens Opens) : ShareLinkTarget
    {
        public override SharedEntryKind Entry => SharedEntryKind.File;

        public override Guid EntryId => FileId;

        public override ShareOpens Opens { get; } = Opens;
    }

    /// <summary>A share link to a folder, by id, reaching what is under it each time; it always opens as a page.</summary>
    public sealed record FolderShareTarget(Guid DirectoryId) : ShareLinkTarget
    {
        public override SharedEntryKind Entry => SharedEntryKind.Folder;

        public override Guid EntryId => DirectoryId;

        public override ShareOpens Opens => ShareOpens.Page;
    }
}
