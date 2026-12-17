using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Shared.Errors;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Storage.Repositories;
using ByteShelfCommon;

namespace ByteShelf.Server.Access.Services
{
    /// <inheritdoc />
    public class ShelfAccessResolver : IShelfAccessResolver
    {
        private readonly IShelfGrantRepository _grantRepository;
        private readonly IShelfKeyGrantRepository _keyGrantRepository;
        private readonly IShelfRepository _shelfRepository;

        public ShelfAccessResolver(IShelfGrantRepository grantRepository, IShelfKeyGrantRepository keyGrantRepository, IShelfRepository shelfRepository)
        {
            _grantRepository = grantRepository;
            _keyGrantRepository = keyGrantRepository;
            _shelfRepository = shelfRepository;
        }

        /// <inheritdoc />
        public async Task<ShelfAccess> ResolveAsync(ShelfCaller caller, Shelf shelf)
        {
            ShelfAccess? access = await GetAccessOnOneAsync(caller, shelf);
            return access ?? throw new NotFoundException($"There is no shelf '{shelf.Name}'.");
        }

        /// <inheritdoc />
        public async Task<ShelfAccess?> FindAsync(ShelfCaller caller, Guid shelfId)
        {
            return await _shelfRepository.GetByIdAsync(shelfId) is Shelf shelf ? await GetAccessOnOneAsync(caller, shelf) : null;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<ShelfAccess>> GetAccessesAsync(ShelfCaller caller)
        {
            IReadOnlyList<Shelf> shelves = await _shelfRepository.GetAllAsync();
            Func<Shelf, ShelfAccess?> accessOn = await GetAccessOnEveryAsync(caller);
            return shelves.Select(accessOn).OfType<ShelfAccess>().ToList();
        }

        /// <summary>The caller's access to one shelf, with the one lookup its grant there needs; null for none.</summary>
        private async Task<ShelfAccess?> GetAccessOnOneAsync(ShelfCaller caller, Shelf shelf)
        {
            switch (caller)
            {
                case KeyCaller key:
                    return ForKey(key, shelf, await _keyGrantRepository.GetAsync(shelf.Id, key.Key.Id));
                case UserCaller user:
                    return user.IsAdmin
                        ? ShelfAccess.ForAdmin(shelf, user)
                        : ForUser(user, shelf, await _grantRepository.GetAsync(shelf.Id, user.Reference.Id));
                case ConnectionCaller connection:
                    // The shelf's ceiling is on the connection itself; its user's access is looked up only where it has one.
                    return connection.Connection.CeilingOn(shelf.Id) is ShelfPermission ceiling
                        ? ForConnection(connection, shelf, await GetAccessOnOneAsync(connection.User, shelf), ceiling)
                        : null;
                default:
                    throw new InvalidOperationException($"No access is defined for a {caller.Kind} caller.");
            }
        }

        /// <summary>The caller's access to each shelf, with every grant it holds read at once.</summary>
        private async Task<Func<Shelf, ShelfAccess?>> GetAccessOnEveryAsync(ShelfCaller caller)
        {
            switch (caller)
            {
                case KeyCaller key:
                    Dictionary<Guid, ShelfKeyGrant> keyGrants = (await _keyGrantRepository.GetForKeyAsync(key.Key.Id))
                        .ToDictionary(held => held.Grant.ShelfId, held => held.Grant);
                    return shelf => ForKey(key, shelf, keyGrants.GetValueOrDefault(shelf.Id));
                case UserCaller user:
                    if (user.IsAdmin)
                    {
                        return shelf => ShelfAccess.ForAdmin(shelf, user);
                    }

                    Dictionary<Guid, ShelfGrant> grants = (await _grantRepository.GetForUserAsync(user.Reference.Id)).ToDictionary(grant => grant.ShelfId);
                    return shelf => ForUser(user, shelf, grants.GetValueOrDefault(shelf.Id));
                case ConnectionCaller connection:
                    Func<Shelf, ShelfAccess?> userAccessOn = await GetAccessOnEveryAsync(connection.User);
                    return shelf => connection.Connection.CeilingOn(shelf.Id) is ShelfPermission ceiling
                        ? ForConnection(connection, shelf, userAccessOn(shelf), ceiling)
                        : null;
                default:
                    throw new InvalidOperationException($"No access is defined for a {caller.Kind} caller.");
            }
        }

        /// <summary>A key's access to a shelf given its grant there; none without one.</summary>
        private static ShelfAccess? ForKey(KeyCaller caller, Shelf shelf, ShelfKeyGrant? grant)
        {
            return grant == null ? null : ShelfAccess.ForKey(shelf, caller, grant.Permission);
        }

        /// <summary>A user's (not an admin's) access to a shelf given their grant there; none without one.</summary>
        private static ShelfAccess? ForUser(UserCaller caller, Shelf shelf, ShelfGrant? grant)
        {
            return grant == null ? null : ShelfAccess.ForUser(shelf, caller, grant.Permission);
        }

        /// <summary>A connection's access to a shelf it was given, under <paramref name="ceiling"/>; none while its user has none there.</summary>
        private static ShelfAccess? ForConnection(ConnectionCaller caller, Shelf shelf, ShelfAccess? userAccess, ShelfPermission ceiling)
        {
            return userAccess == null ? null : ShelfAccess.ForConnection(shelf, caller, userAccess, ceiling);
        }
    }
}
