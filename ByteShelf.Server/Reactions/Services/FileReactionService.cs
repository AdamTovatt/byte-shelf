using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Reactions.Models;
using ByteShelf.Server.Reactions.Repositories;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Storage.Services;
using ByteShelfCommon;
using EasyReasy.Database;

namespace ByteShelf.Server.Reactions.Services
{
    /// <summary>
    /// Giving, taking back and listing reactions to a shelf's live files, each change in its own transaction and logged.
    /// A caller gives and takes back only its own; any access to the shelf allows it, read-only included, and no
    /// reaction moves the file's <c>updatedAt</c>.
    /// </summary>
    public sealed class FileReactionService
    {
        private readonly IDbSessionFactory _sessionFactory;
        private readonly IFileReactionRepository _repository;
        private readonly ShelfTree _shelfTree;
        private readonly ListedFiles _listedFiles;
        private readonly TimeProvider _timeProvider;

        public FileReactionService(IDbSessionFactory sessionFactory, IFileReactionRepository repository, ShelfTree shelfTree, ListedFiles listedFiles, TimeProvider timeProvider)
        {
            _sessionFactory = sessionFactory;
            _repository = repository;
            _shelfTree = shelfTree;
            _listedFiles = listedFiles;
            _timeProvider = timeProvider;
        }

        /// <summary>Gives or takes back each of the caller's reactions in turn, as a batch (<see cref="EntryBatches"/>).</summary>
        /// <exception cref="ArgumentException">The request is not allowed (<see cref="SetReactionsRequest.Normalize"/>).</exception>
        /// <exception cref="OperationCanceledException">The caller went away; the items before it stay done.</exception>
        public Task<IReadOnlyList<ReactionResult>> SetAllAsync(ShelfAccess access, SetReactionsRequest request, CancellationToken cancellationToken)
        {
            return EntryBatches.ApplyAsync(
                request.Normalize(),
                async change => ReactionResult.Reacted(await SetAsync(access, change)),
                ReactionResult.Refused,
                cancellationToken);
        }

        /// <summary>
        /// Gives the file the reaction as the caller, or takes the caller's back (<see cref="ReactionChange.Given"/>);
        /// either is done already when it is so, changing and logging nothing. Answers the file with its reactions.
        /// </summary>
        /// <exception cref="Shared.Errors.NotFoundException">There is no such live file.</exception>
        public async Task<ShelfFile> SetAsync(ShelfAccess access, ReactionChange change)
        {
            ShelfCallerReference reactor = access.Caller.Reference;

            await using (IDbTransactionSession session = await _sessionFactory.CreateSessionWithTransactionAsync())
            {
                FileRecord file = await _shelfTree.GetFileAsync(access.Shelf.Id, EntryReference.ForPath(change.Path), session);
                DateTimeOffset now = _timeProvider.GetUtcNow();
                if (change.Given)
                {
                    await _repository.AddAsync(FileReactionRecord.Of(file.Id, reactor, change.Reaction, now), session);
                }
                else
                {
                    await _repository.DeleteByIdAsync(FileReactionRecord.IdFor(file.Id, reactor, change.Reaction), now, session);
                }

                ShelfFile result = await _listedFiles.RecordOfAsync(file, await _shelfTree.GetDirectoryPathAsync(file.DirectoryId, session), reactor, session);
                await session.CommitAsync();
                return result;
            }
        }

        /// <summary>
        /// A live file's reactions with who gave each: a user by display name, a key by its name to an admin only,
        /// since only admins see keys' names.
        /// </summary>
        /// <exception cref="Shared.Errors.NotFoundException">There is no such live file.</exception>
        public async Task<IReadOnlyList<GivenReaction>> GetAsync(ShelfAccess access, EntryReference reference)
        {
            await using (IDbSession session = await _sessionFactory.CreateSessionAsync())
            {
                FileRecord file = await _shelfTree.GetFileAsync(access.Shelf.Id, reference, session);
                ShelfCallerReference reader = access.Caller.Reference;

                return (await _repository.GetOfFileAsync(file.Id, session))
                    .Select(named => new GivenReaction
                    {
                        Reaction = named.Reaction.Reaction,
                        ReactorKind = named.Reaction.Reactor.ToCallerKind(),
                        ReactorName = named.Reaction.Reactor.Kind == ShelfCallerKind.Key && !access.Caller.IsAdmin ? null : named.ReactorName,
                        Mine = named.Reaction.Reactor == reader,
                        GivenAt = named.Reaction.CreatedAt,
                    })
                    .ToList();
            }
        }
    }
}
