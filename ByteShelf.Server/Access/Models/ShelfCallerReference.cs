using ByteShelfCommon;

namespace ByteShelf.Server.Access.Models
{
    /// <summary>What kind of caller a request is: a user, a key, or a user's connection.</summary>
    /// <remarks>Who can call the server, which is not who a record can name: <see cref="CallerKind"/> says why the two stay apart.</remarks>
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
    public sealed record ShelfCallerReference(ShelfCallerKind Kind, Guid Id)
    {
        /// <summary>The word each kind is stored after, as <c>user:&lt;id&gt;</c>: the one place a kind gets one.</summary>
        private static readonly IReadOnlyDictionary<ShelfCallerKind, string> Prefixes = new Dictionary<ShelfCallerKind, string>
        {
            [ShelfCallerKind.User] = "user",
            [ShelfCallerKind.Key] = "key",
            [ShelfCallerKind.Connection] = "connection",
        };

        /// <summary>The caller as one text column stores it, such as <c>upload.started_by</c>: <c>user:&lt;id&gt;</c>, <c>key:&lt;id&gt;</c> or <c>connection:&lt;id&gt;</c>.</summary>
        public string Format()
        {
            return $"{Prefixes[Kind]}:{Id:D}";
        }

        /// <summary>The kind as the API tells a link's maker.</summary>
        public LinkMakerKind ToLinkMakerKind()
        {
            return Kind switch
            {
                ShelfCallerKind.User => LinkMakerKind.User,
                ShelfCallerKind.Key => LinkMakerKind.Key,
                ShelfCallerKind.Connection => LinkMakerKind.Connection,
                _ => throw new InvalidOperationException($"No link maker is defined for a {Kind} caller."),
            };
        }

        /// <summary>The kind as the API tells a reactor.</summary>
        public CallerKind ToCallerKind()
        {
            return Kind switch
            {
                ShelfCallerKind.User => CallerKind.User,
                ShelfCallerKind.Key => CallerKind.Key,
                _ => throw new InvalidOperationException($"The API tells no {Kind} caller."),
            };
        }

        /// <summary>A caller <see cref="Format"/> stored.</summary>
        /// <exception cref="FormatException">It is not one.</exception>
        public static ShelfCallerReference Parse(string stored)
        {
            int colon = stored.IndexOf(':');
            if (colon > 0 && Guid.TryParseExact(stored[(colon + 1)..], "D", out Guid id))
            {
                string prefix = stored[..colon];
                foreach ((ShelfCallerKind kind, string kindPrefix) in Prefixes)
                {
                    if (kindPrefix == prefix)
                    {
                        return new ShelfCallerReference(kind, id);
                    }
                }
            }

            throw new FormatException($"'{stored}' names no caller.");
        }
    }
}
