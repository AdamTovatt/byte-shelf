using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Services;
using ByteShelf.Server.Links.Models;
using ByteShelf.Server.Links.Repositories;
using ByteShelf.Server.Links.Services;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Shares.Models;
using ByteShelfCommon;

namespace ByteShelf.Server.Shares.Services
{
    /// <summary>
    /// Links that share a file or a folder with someone who has no access: <c>/s/</c> and a code. The row
    /// names the file or folder by id and says what the link opens as (<see cref="ShareLinkTarget"/>). Whoever
    /// holds it may read what it shares until it runs out or is revoked, while its maker may still read the
    /// shelf. What a link may share, as it is made and at each use, is <see cref="SharedEntries"/>'s to say.
    /// </summary>
    public sealed class ShareLinks : LinkStore<ShareLinkTarget>
    {
        /// <summary>The route links point at, served by <c>ShareLinkController</c>; a link is this, a slash and its code.</summary>
        public const string Route = "s";

        private const string OpensPage = "page";
        private const string OpensFile = "file";

        public ShareLinks(ILinkRepository linkRepository, PublicAddress publicAddress, TimeProvider timeProvider, ShelfCallers callers, IShelfAccessResolver accessResolver)
            : base(linkRepository, publicAddress, timeProvider, callers, accessResolver, Route, name: "share")
        {
        }

        /// <summary>
        /// A link to <paramref name="target"/>, made by <paramref name="access"/>'s caller, which works for
        /// <paramref name="lifetime"/>, or for <c>ShareLink.Lifetime.Default</c> when null.
        /// </summary>
        /// <exception cref="ArgumentException">The lifetime is one <c>ShareLink.Lifetime.Normalize</c> refuses.</exception>
        public async Task<ShareLink> CreateAsync(ShelfAccess access, ShareLinkTarget target, TimeSpan? lifetime)
        {
            (LinkRecord link, string url) = await base.CreateAsync(access, target, ShareLink.Lifetime.Normalize(lifetime));
            return new ShareLink { Id = link.Id, Url = url, Entry = target.Entry, Opens = target.Opens, ExpiresAt = link.ExpiresAt };
        }

        /// <inheritdoc />
        private protected override LinkColumns ToColumns(ShareLinkTarget target)
        {
            return target switch
            {
                FileShareTarget file => new LinkColumns { Opens = ToColumn(file.Opens), FileId = file.FileId },
                // Stored though a folder's link opens as nothing else, so that the row reads as the link answers.
                FolderShareTarget folder => new LinkColumns { Opens = ToColumn(folder.Opens), DirectoryId = folder.DirectoryId },
                _ => throw new InvalidOperationException($"No columns are defined for a {target.Entry} link."),
            };
        }

        /// <inheritdoc />
        private protected override ShareLinkTarget FromColumns(LinkColumns columns)
        {
            return columns.DirectoryId is Guid directoryId
                ? new FolderShareTarget(directoryId)
                : new FileShareTarget(columns.FileId!.Value, ToOpens(columns.Opens));
        }

        /// <inheritdoc />
        /// <remarks>Whether what it shares may be served is <see cref="SharedEntries"/>'s to check, on the entry.</remarks>
        private protected override Task RequireMakerMayAsync(ShelfAccess access, ShareLinkTarget target)
        {
            access.Require(ShelfOperation.Read);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        private protected override ShelfLink ListingOf(LinkRecord link, ShareLinkTarget target, LinkMaker maker, string? liveEntryPath)
        {
            return new ShareLinkListing
            {
                Id = link.Id,
                Entry = target.Entry,
                EntryId = target.EntryId,
                Opens = target.Opens,
                Path = liveEntryPath,
                CreatedBy = maker,
                CreatedAt = link.CreatedAt,
                ExpiresAt = link.ExpiresAt,
            };
        }

        private static string ToColumn(ShareOpens opens)
        {
            return opens switch
            {
                ShareOpens.Page => OpensPage,
                ShareOpens.File => OpensFile,
                _ => throw new ArgumentOutOfRangeException(nameof(opens), opens, "Not a way a link opens."),
            };
        }

        private static ShareOpens ToOpens(string? column)
        {
            return column switch
            {
                OpensPage => ShareOpens.Page,
                OpensFile => ShareOpens.File,
                _ => throw new InvalidOperationException($"'{column}' is not a stored way a link opens."),
            };
        }
    }
}
