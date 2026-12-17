using System.Text.Json;
using System.Text.Json.Serialization;
using ByteShelfCommon.Serialization;

namespace ByteShelfCommon
{
    /// <summary>
    /// How someone judged a file, to find it again by that: a fixed set, apart from its description. A file carries
    /// any number; each user or key gives each kind at most once per file, and may give several kinds.
    /// </summary>
    /// <remarks>
    /// Read strictly, unlike <see cref="DerivedKind"/>, which plugins add to: the kinds are fixed, and the server's
    /// table lists them, so another one comes only with a release of the server and its clients together.
    /// </remarks>
    [JsonConverter(typeof(CamelCaseEnumConverter<FileReaction>))]
    public enum FileReaction
    {
        /// <summary>❤️ A favourite: the best photos, what to keep above all.</summary>
        Love,

        /// <summary>👍 A keeper.</summary>
        Good,

        /// <summary>👎 Not worth keeping: a candidate for deleting.</summary>
        Bad,

        /// <summary>😂 Funny.</summary>
        Funny,

        /// <summary>👀 To look at later.</summary>
        ToLookAt,

        /// <summary>✅ Handled: sorted, filed or dealt with.</summary>
        Done,
    }

    /// <summary>How a <see cref="FileReaction"/> is written: its name, as JSON, a query string and the database hold it, and its emoji.</summary>
    public static class FileReactions
    {
        /// <summary>Every kind, in the enum's order, the order a file's reactions are listed in.</summary>
        public static IReadOnlyList<FileReaction> All { get; } = Enum.GetValues<FileReaction>();

        private static readonly Dictionary<string, FileReaction> ByName =
            All.ToDictionary(NameOf, StringComparer.OrdinalIgnoreCase);

        /// <summary>The kind's camelCase name, such as <c>toLookAt</c>.</summary>
        /// <exception cref="ArgumentOutOfRangeException">It is none of the kinds.</exception>
        public static string NameOf(FileReaction reaction)
        {
            return Enum.IsDefined(reaction)
                ? JsonNamingPolicy.CamelCase.ConvertName(reaction.ToString())
                : throw new ArgumentOutOfRangeException(nameof(reaction), reaction, "Not a reaction.");
        }

        /// <summary>The kind named <paramref name="name"/>, whatever its case; false for none.</summary>
        public static bool TryParse(string name, out FileReaction reaction)
        {
            ArgumentNullException.ThrowIfNull(name);
            return ByName.TryGetValue(name, out reaction);
        }

        /// <summary>The kind named <paramref name="name"/>, whatever its case.</summary>
        /// <exception cref="FormatException">It names none of the kinds.</exception>
        public static FileReaction Parse(string name)
        {
            return TryParse(name, out FileReaction reaction) ? reaction : throw new FormatException($"'{name}' is none of the reactions there are.");
        }

        /// <summary>The emoji the kind is shown as.</summary>
        public static string EmojiOf(FileReaction reaction)
        {
            return reaction switch
            {
                FileReaction.Love => "\u2764\uFE0F",
                FileReaction.Good => "\U0001F44D",
                FileReaction.Bad => "\U0001F44E",
                FileReaction.Funny => "\U0001F602",
                FileReaction.ToLookAt => "\U0001F440",
                FileReaction.Done => "\u2705",
                _ => throw new ArgumentOutOfRangeException(nameof(reaction), reaction, "Not a reaction."),
            };
        }
    }
}
