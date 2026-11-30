using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Shared.Auth;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Storage.Repositories;
using ByteShelf.Server.Storage.Services;
using ByteShelfCommon;

namespace ByteShelf.Server.Shares.Services
{
    /// <summary>
    /// Links that share a file or a folder with someone who has no access: <c>/s/</c> and a code
    /// (<see cref="ShareCodes"/>), of which the row keeps only the hash. The row names the file or folder by
    /// id and says what the link opens as (<see cref="ShareLinkTarget"/>). Whoever holds it may read what it
    /// shares until it runs out or is revoked, while its maker may still read the shelf (<see cref="LinkAccess"/>).
    /// What a link may share, as it is made and at each use, is <see cref="SharedEntries"/>'s to say.
    /// </summary>
    public sealed class ShareLinks : LinkStore<ShareLinkTarget>
    {
        /// <summary>The route links point at, served by <c>ShareLinkController</c>; a link is this, a slash and its code.</summary>
        public const string Route = "s";

        private readonly ILinkRepository _linkRepository;

        public ShareLinks(ILinkRepository linkRepository, PublicAddress publicAddress, TimeProvider timeProvider, LinkAccess linkAccess)
            : base(publicAddress, timeProvider, linkAccess, Route)
        {
            _linkRepository = linkRepository;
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
        private protected override async Task<LinkRecord?> FindLiveRowAsync(string secret, DateTimeOffset now)
        {
            return ShareCodes.HashOf(secret) is byte[] hash ? await _linkRepository.GetLiveByCodeHashAsync(hash, now) : null;
        }

        /// <inheritdoc />
        private protected override async Task<string> StoreAsync(LinkRecord link)
        {
            (string code, byte[] hash) = ShareCodes.Create();
            await _linkRepository.InsertAsync(link, hash);
            return code;
        }
    }
}
