using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Reactions.Repositories;
using EasyReasy.Database;

namespace ByteShelf.Server.Access.Services
{
    /// <summary>
    /// How keys and their grants go, in the caller's transaction: the one home for the rules that a key's
    /// grants and reactions go before the key (they refer to it, and a reaction's going is logged rather than
    /// left to the cascade) and that a key goes with its last grant (a key always works somewhere), and for how
    /// a replica writes and removes them as its primary's log says. Each change is logged by the repositories.
    /// </summary>
    public sealed class ShelfKeyRemoval
    {
        private readonly IShelfKeyRepository _keyRepository;
        private readonly IShelfKeyGrantRepository _grantRepository;
        private readonly IFileReactionRepository _reactionRepository;

        public ShelfKeyRemoval(IShelfKeyRepository keyRepository, IShelfKeyGrantRepository grantRepository, IFileReactionRepository reactionRepository)
        {
            _keyRepository = keyRepository;
            _grantRepository = grantRepository;
            _reactionRepository = reactionRepository;
        }

        /// <summary>Takes the shelf from the key, deleting the key when that was its last grant. False when it had no grant there.</summary>
        public async Task<bool> RemoveGrantAsync(Guid shelfId, Guid keyId, DateTimeOffset at, IDbSession session)
        {
            if (!await _grantRepository.DeleteAsync(shelfId, keyId, at, session))
            {
                return false;
            }

            await DeleteIfUngrantedAsync(keyId, at, session);
            return true;
        }

        /// <summary>Takes the shelf from every key, deleting each key it was the last shelf of: for deleting the shelf.</summary>
        public async Task RemoveGrantsOnShelfAsync(Guid shelfId, DateTimeOffset at, IDbSession session)
        {
            foreach (Guid keyId in await _grantRepository.DeleteForShelfAsync(shelfId, at, session))
            {
                await DeleteIfUngrantedAsync(keyId, at, session);
            }
        }

        /// <summary>Deletes the key and its grants. False when there is no such key.</summary>
        public async Task<bool> DeleteKeyAsync(Guid keyId, DateTimeOffset at, IDbSession session)
        {
            await _grantRepository.DeleteForKeyAsync(keyId, at, session);
            await _reactionRepository.DeleteOfReactorAsync(new ShelfCallerReference(ShelfCallerKind.Key, keyId), at, session);
            return await _keyRepository.DeleteByIdAsync(keyId, at, session);
        }

        /// <summary>
        /// Writes a grant as a primary's change log holds it, logged as <paramref name="action"/>; a
        /// different grant for the same key and shelf is removed first.
        /// </summary>
        public Task UpsertReplicatedGrantAsync(ShelfKeyGrant grant, string action, DateTimeOffset at, IDbSession session)
        {
            return _grantRepository.UpsertReplicatedAsync(grant, action, at, session);
        }

        /// <summary>
        /// Removes a grant by id as a primary's change log says, leaving its key: on a replica a key left
        /// without grants goes by its own removal entry, which the primary logged, and a page of the log
        /// may end between the two. False when there is no such grant.
        /// </summary>
        public Task<bool> RemoveReplicatedGrantAsync(Guid id, DateTimeOffset at, IDbSession session)
        {
            return _grantRepository.DeleteByIdAsync(id, at, session);
        }

        /// <summary>
        /// Removes every grant on a shelf the primary deleted, leaving their keys, which go by their own
        /// removal entries as in <see cref="RemoveReplicatedGrantAsync"/>.
        /// </summary>
        public Task RemoveReplicatedGrantsOnShelfAsync(Guid shelfId, DateTimeOffset at, IDbSession session)
        {
            return _grantRepository.DeleteForShelfAsync(shelfId, at, session);
        }

        /// <summary>
        /// Writes a key as a primary's change log holds it, logged as <paramref name="action"/>. A different
        /// key with the same secret is deleted first, with its grants: the log brings them back if they
        /// still exist.
        /// </summary>
        public async Task UpsertReplicatedKeyAsync(ShelfKey key, string action, DateTimeOffset at, IDbSession session)
        {
            if (await _keyRepository.GetBySecretSha256Async(key.SecretSha256, session) is ShelfKey other && other.Id != key.Id)
            {
                await DeleteKeyAsync(other.Id, at, session);
            }

            await _keyRepository.UpsertReplicatedAsync(key, action, at, session);
        }

        /// <summary>Deletes the key when it holds no grant any more.</summary>
        private async Task DeleteIfUngrantedAsync(Guid keyId, DateTimeOffset at, IDbSession session)
        {
            if ((await _grantRepository.GetForKeyAsync(keyId, session)).Count == 0)
            {
                await DeleteKeyAsync(keyId, at, session);
            }
        }
    }
}
