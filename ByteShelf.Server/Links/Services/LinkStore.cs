using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Services;
using ByteShelf.Server.Links.Models;
using ByteShelf.Server.Links.Repositories;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Shared.Errors;
using ByteShelfCommon;

namespace ByteShelf.Server.Links.Services
{
    /// <summary>A link of one kind as its code found it: its row, and its target as that kind's.</summary>
    public sealed record FoundLink<TTarget>(LinkRecord Link, TTarget Target)
        where TTarget : notnull;

    /// <summary>One kind of link as the shelf's list of links knows it (<see cref="LinkService"/>): a <see cref="LinkStore{TTarget}"/>.</summary>
    public interface ILinkKind
    {
        /// <summary>The kind's name in <c>shelf_link.kind</c>.</summary>
        string Name { get; }

        /// <summary>The kind's row as listed.</summary>
        ShelfLink ToListing(ListedLink listed, LinkMaker maker);
    }

    /// <summary>
    /// What every kind of link shares: a link is a <c>shelf_link</c> row holding what it reaches and who made
    /// it, and a code after the kind's route, of which the row keeps only the hash (<see cref="LinkCodes"/>). Each
    /// kind says how its target fills the row's columns, what its maker must still be allowed at each use, and
    /// how it is listed.
    /// </summary>
    /// <remarks>
    /// Making a link needs what its kind's endpoint asks of the caller, and nothing caps how many a caller
    /// makes: a row lives at most as long as its kind's longest lifetime before maintenance removes it.
    /// </remarks>
    public abstract class LinkStore<TTarget> : ILinkKind
        where TTarget : notnull
    {
        private readonly ILinkRepository _linkRepository;
        private readonly PublicAddress _publicAddress;
        private readonly TimeProvider _timeProvider;
        private readonly ShelfCallers _callers;
        private readonly IShelfAccessResolver _accessResolver;
        private readonly string _route;

        /// <param name="route">The route the kind's links point at; a link is this, a slash and its code.</param>
        /// <param name="name">The kind's name in <c>shelf_link.kind</c>.</param>
        private protected LinkStore(
            ILinkRepository linkRepository,
            PublicAddress publicAddress,
            TimeProvider timeProvider,
            ShelfCallers callers,
            IShelfAccessResolver accessResolver,
            string route,
            string name)
        {
            _linkRepository = linkRepository;
            _publicAddress = publicAddress;
            _timeProvider = timeProvider;
            _callers = callers;
            _accessResolver = accessResolver;
            _route = route;
            Name = name;
        }

        /// <inheritdoc />
        public string Name { get; }

        /// <summary>The link a code names, when it is one of this kind and has neither run out nor been revoked.</summary>
        public async Task<FoundLink<TTarget>?> FindAsync(string code)
        {
            if (LinkCodes.HashOf(code) is not byte[] hash)
            {
                return null;
            }

            // Codes of every kind are alike, so a code may name a row of another kind, which is not this kind's link.
            StoredLink? stored = await _linkRepository.GetLiveByCodeHashAsync(hash, _timeProvider.GetUtcNow());
            return stored != null && stored.Kind == Name ? new FoundLink<TTarget>(stored.Link, FromColumns(stored.Target)) : null;
        }

        /// <summary>
        /// What a public request through a link works with: the link, its target, and its maker's access as
        /// it is now, once the maker may still do what the link does (<see cref="ResolveAsync"/>).
        /// </summary>
        /// <exception cref="NotFoundException">
        /// No such link, it ran out or was revoked, or its maker has no access to the shelf any more;
        /// <paramref name="notValidMessage"/> in every case, which tells the holder no more than that.
        /// </exception>
        public async Task<(ShelfAccess Access, FoundLink<TTarget> Found)> OpenAsync(string code, string notValidMessage)
        {
            FoundLink<TTarget> found = await FindAsync(code) ?? throw new NotFoundException(notValidMessage);
            return (await ResolveAsync(found, notValidMessage), found);
        }

        /// <summary>
        /// As <see cref="OpenAsync"/>, of a link found already: the access it works with, its maker's as it is
        /// now, checked as for any request, once the maker may still do what the link does
        /// (<see cref="RequireMakerMayAsync"/>). A link stops working while its maker has no access to the shelf,
        /// and works again if that access comes back before it runs out.
        /// </summary>
        /// <exception cref="NotFoundException">
        /// Its maker is gone or has no access to the shelf any more; <paramref name="notValidMessage"/>, never the
        /// resolver's, which names the shelf to someone who may never have known it.
        /// </exception>
        public async Task<ShelfAccess> ResolveAsync(FoundLink<TTarget> found, string notValidMessage)
        {
            // The row goes with its maker or shelf, so either is only missing when it went since the row was read.
            ShelfCaller caller = await _callers.FindAsync(found.Link.CreatedBy) ?? throw new NotFoundException(notValidMessage);
            ShelfAccess access = await _accessResolver.FindAsync(caller, found.Link.ShelfId) ?? throw new NotFoundException(notValidMessage);
            await RequireMakerMayAsync(access, found.Target);
            return access;
        }

        /// <inheritdoc />
        public ShelfLink ToListing(ListedLink listed, LinkMaker maker)
        {
            return ListingOf(listed.Stored.Link, FromColumns(listed.Stored.Target), maker, listed.LiveEntryPath);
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
                CreatedBy = access.Caller.Reference,
                CreatedAt = now,
                ExpiresAt = now + lifetime,
            };

            (string code, byte[] hash) = LinkCodes.Create();
            await _linkRepository.InsertAsync(new StoredLink(link, Name, ToColumns(target)), hash);
            return (link, _publicAddress.LinkTo($"/{_route}/{code}"));
        }

        /// <summary>The row's columns that hold <paramref name="target"/>.</summary>
        private protected abstract LinkColumns ToColumns(TTarget target);

        /// <summary>The target a row of this kind holds.</summary>
        private protected abstract TTarget FromColumns(LinkColumns columns);

        /// <summary>Checks, at each use, that the link's maker may still do what it does, refusing as the request itself would be refused.</summary>
        private protected abstract Task RequireMakerMayAsync(ShelfAccess access, TTarget target);

        /// <summary>
        /// The link as listed, with <paramref name="maker"/>, and the path of the file or folder it names while
        /// that is live (null while it is in the trash, and for a kind that names none).
        /// </summary>
        private protected abstract ShelfLink ListingOf(LinkRecord link, TTarget target, LinkMaker maker, string? liveEntryPath);
    }
}
