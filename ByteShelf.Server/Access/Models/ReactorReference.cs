using ByteShelfCommon;

namespace ByteShelf.Server.Access.Models
{
    /// <summary>
    /// Who gave a reaction, or whose reactions a caller sees as its own (<see cref="ShelfCaller.Reactor"/>): a user or a
    /// key, never a connection, which reacts as its user.
    /// </summary>
    public sealed record ReactorReference(ReactorKind Kind, Guid Id)
    {
        /// <summary>The reactor as the caller it is, as deleting one names it and as one text column stores it.</summary>
        public ShelfCallerReference ToCaller()
        {
            return Kind switch
            {
                ReactorKind.User => new ShelfCallerReference(ShelfCallerKind.User, Id),
                ReactorKind.Key => new ShelfCallerReference(ShelfCallerKind.Key, Id),
                _ => throw new InvalidOperationException($"No caller is a {Kind} reactor."),
            };
        }
    }
}
