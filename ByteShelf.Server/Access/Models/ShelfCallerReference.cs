namespace ByteShelf.Server.Access.Models
{
    /// <summary>What kind of caller a request is: a user, a key, or a user's connection.</summary>
    public enum ShelfCallerKind
    {
        User = 0,
        Key = 1,
        Connection = 2,
    }

    /// <summary>
    /// Names a caller to find again later, as an upload link does for whoever made it:
    /// <c>ShelfCallers.FindAsync</c> answers the caller as it is then, or null once it is gone.
    /// </summary>
    public sealed record ShelfCallerReference(ShelfCallerKind Kind, Guid Id);
}
