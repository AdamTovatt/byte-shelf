using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Links.Models;
using ByteShelf.Server.Links.Repositories;
using ByteShelf.Server.Shared.Errors;
using ByteShelfCommon;

namespace ByteShelf.Server.Links.Services
{
    /// <inheritdoc />
    public class LinkService : ILinkService
    {
        private readonly ILinkRepository _linkRepository;
        private readonly TimeProvider _timeProvider;
        private readonly IReadOnlyDictionary<string, ILinkKind> _kinds;

        public LinkService(ILinkRepository linkRepository, TimeProvider timeProvider, IEnumerable<ILinkKind> kinds)
        {
            _linkRepository = linkRepository;
            _timeProvider = timeProvider;
            _kinds = kinds.ToDictionary(kind => kind.Name);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<ShelfLink>> ListAsync(ShelfAccess access)
        {
            IReadOnlyList<ListedLink> listed = await _linkRepository.GetLiveForShelfAsync(access.Shelf.Id, VisibleMaker(access), _timeProvider.GetUtcNow());
            return listed.Select(each => ToShelfLink(each, access.Caller.Reference)).ToList();
        }

        /// <inheritdoc />
        public async Task RevokeAsync(ShelfAccess access, Guid linkId)
        {
            if (!await _linkRepository.DeleteAsync(access.Shelf.Id, linkId, VisibleMaker(access)))
            {
                throw new NotFoundException($"There is no link {linkId:D} on the shelf '{access.Shelf.Name}' that you may revoke.");
            }
        }

        /// <summary>Whose links the caller sees: everyone's (null) when it may write on the shelf, else its own. The one place the rule lives.</summary>
        private static ShelfCallerReference? VisibleMaker(ShelfAccess access)
        {
            return access.Allows(ShelfOperation.Write) ? null : access.Caller.Reference;
        }

        private ShelfLink ToShelfLink(ListedLink listed, ShelfCallerReference caller)
        {
            LinkRecord link = listed.Stored.Link;
            LinkMaker maker = new LinkMaker
            {
                Kind = link.CreatedBy.Kind switch
                {
                    ShelfCallerKind.User => LinkMakerKind.User,
                    ShelfCallerKind.Key => LinkMakerKind.Key,
                    ShelfCallerKind.Connection => LinkMakerKind.Connection,
                    _ => throw new InvalidOperationException($"No link maker is defined for a {link.CreatedBy.Kind} caller."),
                },
                Id = link.CreatedBy.Id,
                Name = listed.MakerName,
                IsCaller = link.CreatedBy == caller,
            };

            // The table's CHECK allows only the kinds there are, each of which registers itself.
            return _kinds.TryGetValue(listed.Stored.Kind, out ILinkKind? kind)
                ? kind.ToListing(listed, maker)
                : throw new InvalidOperationException($"No kind of link is named '{listed.Stored.Kind}'.");
        }
    }
}
