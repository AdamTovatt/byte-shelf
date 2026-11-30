using ByteShelf.Server.Access.Models;

namespace ByteShelf.Server.Links.Models
{
    /// <summary>
    /// What every link is: a link on a shelf, made by <see cref="CreatedBy"/>, whose access it works with,
    /// until <see cref="ExpiresAt"/>. What it reaches is its kind's (<see cref="Services.LinkStore{TTarget}"/>).
    /// </summary>
    public sealed record LinkRecord
    {
        public required Guid Id { get; init; }
        public required Guid ShelfId { get; init; }
        public required ShelfCallerReference CreatedBy { get; init; }
        public required DateTimeOffset CreatedAt { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
    }

    /// <summary>
    /// The columns of a <c>shelf_link</c> row that say what its link reaches. Which a kind fills, and with what,
    /// is the kind's to say; the table's CHECK holds each kind to its own.
    /// </summary>
    public sealed record LinkColumns
    {
        /// <summary>What a file's share link opens as, as stored: <c>page</c> or <c>file</c>. A folder's has none: it opens as a page alone.</summary>
        public string? Opens { get; init; }

        /// <summary>The file the link names; the row goes when the file does.</summary>
        public Guid? FileId { get; init; }

        /// <summary>The folder the link names; the row goes when the folder does.</summary>
        public Guid? DirectoryId { get; init; }

        public string? Path { get; init; }
        public bool? Overwrite { get; init; }
        public string? Description { get; init; }
    }

    /// <summary>A <c>shelf_link</c> row: the link, its kind's name (<c>kind</c>), and what it reaches.</summary>
    public sealed record StoredLink(LinkRecord Link, string Kind, LinkColumns Target);

    /// <summary>
    /// A link as listed: its row, the name of the user or key that made it, and the path of the file or folder
    /// it names while that is live (null while it is in the trash, and for a link that names none).
    /// </summary>
    public sealed record ListedLink(StoredLink Stored, string MakerName, string? LiveEntryPath);
}
