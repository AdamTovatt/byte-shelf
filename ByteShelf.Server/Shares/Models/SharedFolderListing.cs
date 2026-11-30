namespace ByteShelf.Server.Shares.Models
{
    /// <summary>
    /// What a folder under a folder link holds, the shared folder itself included: its folders and files,
    /// each by name, leaving out every encrypted one.
    /// </summary>
    public sealed class SharedFolderListing
    {
        /// <summary>The folder's name; "Shared folder" for the shared folder itself when it is a shelf's root, which never shows the shelf's name.</summary>
        public required string Name { get; init; }

        /// <summary>Its path below the shared folder: <c>/</c> for the shared folder itself.</summary>
        public required string Path { get; init; }

        public required IReadOnlyList<SharedFolder> Folders { get; init; }

        public required IReadOnlyList<SharedFile> Files { get; init; }
    }

    /// <summary>A folder as a folder link's listing shows it.</summary>
    public sealed class SharedFolder
    {
        public required string Name { get; init; }

        /// <summary>Its path below the shared folder.</summary>
        public required string Path { get; init; }

        /// <summary>How many folders and files it holds directly that the link reaches: encrypted ones are not counted.</summary>
        public required int ItemCount { get; init; }
    }
}
