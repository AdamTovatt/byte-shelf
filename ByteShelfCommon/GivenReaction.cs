namespace ByteShelfCommon
{
    /// <summary>One reaction to a file, with who gave it, as a file's reactions list them.</summary>
    public sealed class GivenReaction : IReactionItem
    {
        /// <summary>The kind given.</summary>
        public required FileReaction Reaction { get; init; }

        /// <summary>Whether a user or a key gave it.</summary>
        public required ReactorKind ReactorKind { get; init; }

        /// <summary>
        /// Who gave it: a user's display name, or a key's name, which only admins are told; null for a key to anyone
        /// else.
        /// </summary>
        public string? ReactorName { get; init; }

        /// <summary>Whether the caller gave it.</summary>
        public required bool Mine { get; init; }

        /// <summary>When it was given.</summary>
        public required DateTimeOffset GivenAt { get; init; }
    }
}
