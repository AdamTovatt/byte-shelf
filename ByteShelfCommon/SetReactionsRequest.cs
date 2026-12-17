namespace ByteShelfCommon
{
    /// <summary>
    /// Gives or takes back the caller's own reactions to files, as <see cref="EntryBatch"/> applies a batch: either
    /// <see cref="Reactions"/>, each a file with its own change, or one <see cref="Reaction"/> given or taken back
    /// (<see cref="Given"/>) for every file in <see cref="Paths"/>.
    /// </summary>
    public sealed class SetReactionsRequest
    {
        /// <summary>Each change, in order; leave <see cref="Paths"/>, <see cref="Reaction"/> and <see cref="Given"/> out with these.</summary>
        public IReadOnlyList<ReactionChange>? Reactions { get; init; }

        /// <summary>The files that all get the same change, in order.</summary>
        public IReadOnlyList<string>? Paths { get; init; }

        /// <summary>The reaction every file in <see cref="Paths"/> is given or loses.</summary>
        public FileReaction? Reaction { get; init; }

        /// <summary>True to give every file in <see cref="Paths"/> the reaction, false to take it back.</summary>
        public bool? Given { get; init; }

        /// <summary>A request giving the files <paramref name="paths"/> <paramref name="reaction"/>, or taking it back.</summary>
        public static SetReactionsRequest ForPaths(IReadOnlyList<string> paths, FileReaction reaction, bool given)
        {
            return new SetReactionsRequest { Paths = paths, Reaction = reaction, Given = given };
        }

        /// <summary>
        /// The changes in order, every path normalized: <see cref="Reactions"/>, or one per path in <see cref="Paths"/>
        /// with <see cref="Reaction"/> and <see cref="Given"/>.
        /// </summary>
        /// <exception cref="ArgumentException">
        /// Neither form or both is given, there are not 1 to <see cref="EntryBatch.MaxItems"/> items, the paths form
        /// lacks its reaction or whether it is given, or a path or reaction is not allowed.
        /// </exception>
        public IReadOnlyList<ReactionChange> Normalize()
        {
            if (Reactions != null)
            {
                if (Paths != null || Reaction != null || Given != null)
                {
                    throw new ArgumentException("Give reactions, or paths with one reaction, not both.");
                }

                return EntryBatch.Check(Reactions, "reactions")
                    .Select(change => new ReactionChange { Path = ShelfPath.Normalize(change.Path), Reaction = Checked(change.Reaction), Given = change.Given })
                    .ToList();
            }

            if (Paths == null || Reaction is not FileReaction reaction || Given is not bool given)
            {
                throw new ArgumentException("Give reactions, or paths with one reaction and whether it is given.");
            }

            FileReaction checkedReaction = Checked(reaction);
            return EntryBatch.Check(Paths, "paths")
                .Select(path => new ReactionChange { Path = ShelfPath.Normalize(path), Reaction = checkedReaction, Given = given })
                .ToList();
        }

        private static FileReaction Checked(FileReaction reaction)
        {
            return Enum.IsDefined(reaction) ? reaction : throw new ArgumentException($"{reaction} is none of the reactions there are.");
        }
    }
}
