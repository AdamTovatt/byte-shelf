using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Services;
using ByteShelf.Server.Links.Models;
using ByteShelf.Server.Links.Repositories;
using ByteShelf.Server.Links.Services;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Storage.Models;
using ByteShelfCommon;

namespace ByteShelf.Server.Storage.Services
{
    /// <summary>
    /// Links to store one file without signing in: <see cref="Route"/> and a code. The link's row holds its
    /// <see cref="UploadLinkTarget"/>; at each use its maker must still be allowed to store there.
    /// </summary>
    public sealed class UploadLinks : LinkStore<UploadLinkTarget>
    {
        /// <summary>The route links point at; a link is this, a slash and its code.</summary>
        public const string Route = "api/upload-links";

        private readonly ShelfEncryption _encryption;

        public UploadLinks(
            ILinkRepository linkRepository,
            PublicAddress publicAddress,
            TimeProvider timeProvider,
            ShelfCallers callers,
            IShelfAccessResolver accessResolver,
            ShelfEncryption encryption)
            : base(linkRepository, publicAddress, timeProvider, callers, accessResolver, Route, name: "upload")
        {
            _encryption = encryption;
        }

        /// <summary>A link made by <paramref name="access"/>'s caller to store a file as <paramref name="request"/> asks.</summary>
        public async Task<UploadLink> CreateAsync(ShelfAccess access, NormalizedUploadLinkRequest request)
        {
            (LinkRecord link, string url) = await CreateAsync(access, new UploadLinkTarget(request.Path, request.Overwrite, request.Description), request.Lifetime);
            return new UploadLink { Id = link.Id, Url = url, ExpiresAt = link.ExpiresAt, Path = request.Path, Overwrite = request.Overwrite };
        }

        /// <inheritdoc />
        private protected override LinkColumns ToColumns(UploadLinkTarget target)
        {
            return new LinkColumns { Path = target.Path, Overwrite = target.Overwrite, Description = target.Description };
        }

        /// <inheritdoc />
        private protected override UploadLinkTarget FromColumns(LinkColumns columns)
        {
            return new UploadLinkTarget(columns.Path!, columns.Overwrite!.Value, columns.Description);
        }

        /// <inheritdoc />
        /// <exception cref="Shared.Errors.PermissionDeniedException">The maker may no longer store there, or overwrite when the link does.</exception>
        /// <exception cref="Shared.Errors.ConflictException">The link's place is under an encrypted directory or holds an encrypted file.</exception>
        private protected override async Task RequireMakerMayAsync(ShelfAccess access, UploadLinkTarget target)
        {
            access.RequireStore(target.Overwrite);

            // Checked again: the place may have been encrypted since the link was made.
            await _encryption.RequireLinkTargetAsync(access.Shelf.Id, target.Path);
        }

        /// <inheritdoc />
        private protected override ShelfLink ListingOf(LinkRecord link, UploadLinkTarget target, LinkMaker maker, string? liveEntryPath)
        {
            return new UploadLinkListing
            {
                Id = link.Id,
                Path = target.Path,
                Overwrite = target.Overwrite,
                Description = target.Description,
                CreatedBy = maker,
                CreatedAt = link.CreatedAt,
                ExpiresAt = link.ExpiresAt,
            };
        }
    }
}
