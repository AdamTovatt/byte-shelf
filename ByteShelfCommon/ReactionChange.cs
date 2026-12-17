namespace ByteShelfCommon
{
    /// <summary>One change in a <see cref="SetReactionsRequest"/>: the caller gives the file at <see cref="Path"/> <see cref="Reaction"/>, or takes it back.</summary>
    public sealed class ReactionChange
    {
        /// <summary>The file's path.</summary>
        public required string Path { get; init; }

        /// <summary>The kind given or taken back.</summary>
        public required FileReaction Reaction { get; init; }

        /// <summary>True to give it, false to take it back; either is done already when it is so.</summary>
        public required bool Given { get; init; }
    }
}
