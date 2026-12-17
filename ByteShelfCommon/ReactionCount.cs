namespace ByteShelfCommon
{
    /// <summary>How many gave a file one kind of reaction, and whether the caller is among them.</summary>
    public sealed class ReactionCount : IReactionItem
    {
        /// <summary>The kind given.</summary>
        public required FileReaction Reaction { get; init; }

        /// <summary>How many users and keys gave it, at least 1.</summary>
        public required int Count { get; init; }

        /// <summary>Whether the caller gave it.</summary>
        public required bool Mine { get; init; }
    }
}
