using ByteShelfCommon;

namespace ByteShelf.Tools
{
    /// <summary>A reaction written as a person or an agent would: its name, in any case.</summary>
    internal static class ReactionNames
    {
        /// <summary>The reactions by name, for a tool's parameter (a test checks it names every one).</summary>
        public const string All = "love, good, bad, funny, toLookAt or done";

        /// <summary>
        /// The reactions by name, each with what it marks a file as, the one wording of that for the tools and what they
        /// tell an agent (a test checks it names every one).
        /// </summary>
        public const string WithMeanings = "love (a favourite), good (a keeper), bad (not worth keeping), funny, toLookAt (to look at later) or done (dealt with)";

        /// <summary>The reaction <paramref name="text"/> names.</summary>
        /// <exception cref="UsageException">It names none of the reactions.</exception>
        public static FileReaction Parse(string text)
        {
            return FileReactions.TryParse(text.Trim(), out FileReaction reaction)
                ? reaction
                : throw new UsageException($"'{text}' is none of the reactions: {TextFormat.ReactionKinds}.");
        }
    }
}
