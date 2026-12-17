using ByteShelf.Server.Access.Models;
using ByteShelf.Server.ChangeLog.Models;
using ByteShelfCommon;

namespace ByteShelf.Server.Reactions.Models
{
    /// <summary>
    /// A <c>file_reaction</c> row, as the change log holds it: one kind a user or key gave a file. The table holds
    /// the kind by its name (<see cref="FileReactions.NameOf"/>), which its check lists.
    /// </summary>
    public sealed class FileReactionRecord
    {
        /// <summary><see cref="IdFor"/> of <see cref="FileId"/>, <see cref="Reactor"/> and <see cref="Reaction"/>.</summary>
        public required Guid Id { get; init; }

        public required Guid FileId { get; init; }

        /// <summary>Who gave it.</summary>
        public required ShelfCallerReference Reactor { get; init; }

        public required FileReaction Reaction { get; init; }

        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>The scope of a reaction's id (<see cref="StableEntityId"/>), which no plugin's id can be, as it holds an underscore.</summary>
        private const string IdScope = "file_reaction";

        public static Guid IdFor(Guid fileId, ShelfCallerReference reactor, FileReaction reaction)
        {
            return StableEntityId.For(IdScope, $"{fileId:D}:{reactor.Format()}:{FileReactions.NameOf(reaction)}");
        }

        public static FileReactionRecord Of(Guid fileId, ShelfCallerReference reactor, FileReaction reaction, DateTimeOffset createdAt)
        {
            return new FileReactionRecord { Id = IdFor(fileId, reactor, reaction), FileId = fileId, Reactor = reactor, Reaction = reaction, CreatedAt = createdAt };
        }
    }
}
