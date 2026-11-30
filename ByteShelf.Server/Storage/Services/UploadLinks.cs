using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Shared.Auth;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Storage.Repositories;
using ByteShelfCommon;

namespace ByteShelf.Server.Storage.Services
{
    /// <summary>
    /// Links to store one file without signing in. The link's row holds its <see cref="UploadLinkTarget"/>,
    /// and its URL a token signed by <see cref="LinkTokens"/> naming the row; the maker's access is checked
    /// again when it is used (<see cref="LinkAccess"/>).
    /// </summary>
    public sealed class UploadLinks : LinkStore<UploadLinkTarget>
    {
        /// <summary>The route links point at; a link is this, a slash and its token.</summary>
        public const string Route = "api/upload-links";

        /// <summary>What the kind's signing key is derived from: changing it ends every upload link made before.</summary>
        private const string Purpose = "upload-link";

        private readonly LinkTokens _tokens;
        private readonly ILinkRepository _linkRepository;

        public UploadLinks(LinkTokens tokens, ILinkRepository linkRepository, PublicAddress publicAddress, TimeProvider timeProvider, LinkAccess linkAccess)
            : base(publicAddress, timeProvider, linkAccess, Route)
        {
            _tokens = tokens;
            _linkRepository = linkRepository;
        }

        /// <summary>A link made by <paramref name="access"/>'s caller to store a file as <paramref name="request"/> asks.</summary>
        public async Task<UploadLink> CreateAsync(ShelfAccess access, NormalizedUploadLinkRequest request)
        {
            (LinkRecord link, string url) = await CreateAsync(access, new UploadLinkTarget(request.Path, request.Overwrite, request.Description), request.Lifetime);
            return new UploadLink { Id = link.Id, Url = url, ExpiresAt = link.ExpiresAt, Path = request.Path, Overwrite = request.Overwrite };
        }

        /// <inheritdoc />
        private protected override async Task<LinkRecord?> FindLiveRowAsync(string secret, DateTimeOffset now)
        {
            return _tokens.TryRead(Purpose, secret, out Guid linkId) ? await _linkRepository.GetLiveAsync(linkId, now) : null;
        }

        /// <inheritdoc />
        private protected override async Task<string> StoreAsync(LinkRecord link)
        {
            await _linkRepository.InsertAsync(link, codeHash: null);
            return _tokens.Create(Purpose, link.Id);
        }
    }
}
