namespace ByteShelfCommon
{
    /// <summary>
    /// What one change of a <see cref="SetReactionsRequest"/> came to: done, with the <see cref="File"/> and its
    /// reactions as they are now, or refused with <see cref="Error"/>.
    /// </summary>
    public sealed class ReactionResult : IEntryBatchResult
    {
        /// <summary>The file's path, normalized.</summary>
        public required string Path { get; init; }

        /// <summary>The file with its reactions; null when the change was refused.</summary>
        public ShelfFile? File { get; init; }

        /// <inheritdoc />
        public ErrorResponse? Error { get; init; }

        /// <summary>A change done, leaving <paramref name="file"/>.</summary>
        public static ReactionResult Reacted(ShelfFile file)
        {
            return new ReactionResult { Path = file.Path, File = file };
        }

        /// <summary><paramref name="change"/> refused, for <paramref name="error"/>.</summary>
        public static ReactionResult Refused(ReactionChange change, ErrorResponse error)
        {
            return new ReactionResult { Path = change.Path, Error = error };
        }
    }
}
