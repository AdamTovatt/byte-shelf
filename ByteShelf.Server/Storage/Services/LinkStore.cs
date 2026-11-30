using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Shared.Errors;
using ByteShelf.Server.Storage.Models;

namespace ByteShelf.Server.Storage.Services
{
    /// <summary>A link of one kind as its URL found it: its row, and its target as that kind's.</summary>
    public sealed record FoundLink<TTarget>(LinkRecord Link, TTarget Target)
        where TTarget : LinkTarget;

    /// <summary>
    /// What every kind of link shares: a link is a <c>shelf_link</c> row holding its target and who made
    /// it, and a secret after the kind's route that names the row. Each kind (<see cref="Shares.Services.ShareLinks"/>,
    /// <see cref="UploadLinks"/>) says what the secret is and how it finds the row, and what it answers
    /// when made.
    /// </summary>
    /// <remarks>
    /// Making a link needs only access to the shelf, and nothing caps how many a caller makes: a row
    /// lives at most as long as its kind's longest lifetime before maintenance removes it.
    /// </remarks>
    public abstract class LinkStore<TTarget>
        where TTarget : LinkTarget
    {
        private readonly PublicAddress _publicAddress;
        private readonly TimeProvider _timeProvider;
        private readonly LinkAccess _linkAccess;
        private readonly string _route;

        /// <param name="route">The route the kind's links point at; a link is this, a slash and its secret.</param>
        private protected LinkStore(PublicAddress publicAddress, TimeProvider timeProvider, LinkAccess linkAccess, string route)
        {
            _publicAddress = publicAddress;
            _timeProvider = timeProvider;
            _linkAccess = linkAccess;
            _route = route;
        }

        /// <summary>The link a secret names, when it is one of this kind and has neither run out nor been revoked.</summary>
        public async Task<FoundLink<TTarget>?> FindAsync(string secret)
        {
            // A row of another kind is never named, as each kind's secrets name only its own rows; the match
            // on the target's type is what guarantees it.
            LinkRecord? link = await FindLiveRowAsync(secret, _timeProvider.GetUtcNow());
            return link is { Target: TTarget target } ? new FoundLink<TTarget>(link, target) : null;
        }

        /// <summary>
        /// What a public request through a link works with: the link, its target, and its maker's access as
        /// it is now, once the maker may still do what the link does (<see cref="LinkAccess.ResolveAsync"/>).
        /// </summary>
        /// <exception cref="NotFoundException">
        /// No such link, it ran out or was revoked, or its maker has no access to the shelf any more;
        /// <paramref name="notValidMessage"/> in every case, which tells the holder no more than that.
        /// </exception>
        public async Task<(ShelfAccess Access, FoundLink<TTarget> Found)> OpenAsync(string secret, string notValidMessage)
        {
            FoundLink<TTarget> found = await FindAsync(secret) ?? throw new NotFoundException(notValidMessage);
            return (await ResolveAsync(found.Link, notValidMessage), found);
        }

        /// <summary>As <see cref="OpenAsync"/>, of a link found already: its maker's access as it is now.</summary>
        /// <exception cref="NotFoundException">Its maker has no access to the shelf any more; <paramref name="notValidMessage"/>.</exception>
        public async Task<ShelfAccess> ResolveAsync(LinkRecord link, string notValidMessage)
        {
            return await _linkAccess.ResolveAsync(link, notValidMessage);
        }

        /// <summary>
        /// Stores a link to <paramref name="target"/> made by <paramref name="access"/>'s caller, working
        /// for <paramref name="lifetime"/>, and answers its row and its URL, made by <see cref="PublicAddress.LinkTo"/>.
        /// </summary>
        private protected async Task<(LinkRecord Link, string Url)> CreateAsync(ShelfAccess access, TTarget target, TimeSpan lifetime)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            LinkRecord link = new LinkRecord
            {
                Id = Guid.NewGuid(),
                ShelfId = access.Shelf.Id,
                Target = target,
                CreatedBy = access.Caller.Reference,
                CreatedAt = now,
                ExpiresAt = now + lifetime,
            };

            string secret = await StoreAsync(link);
            return (link, _publicAddress.LinkTo($"/{_route}/{secret}"));
        }

        /// <summary>The live row a secret of this kind names; null when it names none, or cannot be one of this kind's.</summary>
        private protected abstract Task<LinkRecord?> FindLiveRowAsync(string secret, DateTimeOffset now);

        /// <summary>Stores the link's row, and answers the secret that names it, which nothing keeps.</summary>
        private protected abstract Task<string> StoreAsync(LinkRecord link);
    }
}
