namespace ByteShelfCommon
{
    /// <summary>
    /// A link that shares a file or a folder with someone who has no access to the shelf, working without
    /// signing in until it runs out or is revoked. It names its file or folder by id: a file stored over the
    /// shared one later is a new file it does not reach, and while what it shares is in the trash it answers
    /// not found, working again once that is restored. A folder link reaches what is under the folder each
    /// time it is used, never an encrypted file or folder. It reads with the access of whoever made it,
    /// checked again each time, so it stops working while that access is gone.
    /// </summary>
    public sealed record ShareLink
    {
        /// <summary>How long a share link may work: a day by default, long enough to pass on to someone, and at most 7 days.</summary>
        public static readonly LinkLifetime Lifetime = new LinkLifetime(TimeSpan.FromHours(24), TimeSpan.FromDays(7));

        /// <summary>The link's id, which revokes it (<see cref="ShelfLink.Id"/>).</summary>
        public required Guid Id { get; init; }

        /// <summary>
        /// The link, <c>/s/</c> and a code. The server answers it on its public URL when it has one configured,
        /// and otherwise relative to its own root; <c>ByteShelfHttpClient</c> makes a relative one absolute on
        /// the address it reached the server at. For a link that opens as <see cref="ShareOpens.File"/>, add
        /// <c>?download=true</c> to have a browser save the file rather than show it.
        /// </summary>
        public required string Url { get; init; }

        /// <summary>Whether it shares a file or a folder.</summary>
        public required SharedEntryKind Entry { get; init; }

        /// <summary>What it answers when opened: a page, always for a folder, or the file's contents.</summary>
        public required ShareOpens Opens { get; init; }

        /// <summary>When the link stops working.</summary>
        public required DateTimeOffset ExpiresAt { get; init; }
    }
}
