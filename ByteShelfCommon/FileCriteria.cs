using System.Globalization;
using System.Text;

namespace ByteShelfCommon
{
    /// <summary>
    /// Which of a shelf's live files a search looks at: every criterion that is set must hold, and none
    /// set takes every file. <see cref="FileSearch"/> pages the files found, and
    /// <see cref="DuplicateSearch"/> the groups of them with the same contents; each takes its criteria
    /// from one of these.
    /// </summary>
    public class FileCriteria
    {
        /// <summary>The most <see cref="PluginFields"/> one search may have.</summary>
        public const int MaxPluginFields = 20;

        /// <summary>Criteria to set with an object initializer.</summary>
        public FileCriteria()
        {
        }

        /// <summary>A copy of <paramref name="criteria"/>'s criteria, as they are.</summary>
        public FileCriteria(FileCriteria criteria)
        {
            ArgumentNullException.ThrowIfNull(criteria);
            Under = criteria.Under;
            Text = criteria.Text;
            ContentType = criteria.ContentType;
            MinSizeBytes = criteria.MinSizeBytes;
            MaxSizeBytes = criteria.MaxSizeBytes;
            CreatedFrom = criteria.CreatedFrom;
            CreatedBefore = criteria.CreatedBefore;
            UpdatedFrom = criteria.UpdatedFrom;
            UpdatedBefore = criteria.UpdatedBefore;
            Sha256 = criteria.Sha256;
            HasDescription = criteria.HasDescription;
            TakenFrom = criteria.TakenFrom;
            TakenBefore = criteria.TakenBefore;
            HasGps = criteria.HasGps;
            MinDurationSeconds = criteria.MinDurationSeconds;
            MaxDurationSeconds = criteria.MaxDurationSeconds;
            MinPageCount = criteria.MinPageCount;
            MaxPageCount = criteria.MaxPageCount;
            Reaction = criteria.Reaction;
            MyReaction = criteria.MyReaction;
            PluginFields = criteria.PluginFields;
        }

        /// <summary>The directory to search, everything under it included; the shelf's root when null.</summary>
        public string? Under { get; init; }

        /// <summary>
        /// Text the file's name or description contains, ignoring case, or the title or camera its
        /// contents carry (<see cref="FileMetadata"/>), or a field a plugin declares to be searched.
        /// </summary>
        public string? Text { get; init; }

        /// <summary>
        /// The media type, such as <c>application/pdf</c>, or every subtype of one, such as <c>image/*</c>.
        /// Parameters such as <c>; charset=utf-8</c> on a stored type are ignored, and so is case.
        /// </summary>
        public string? ContentType { get; init; }

        /// <summary>The fewest bytes a file may have.</summary>
        public long? MinSizeBytes { get; init; }

        /// <summary>The most bytes a file may have.</summary>
        public long? MaxSizeBytes { get; init; }

        /// <summary>Stored at or after this.</summary>
        public DateTimeOffset? CreatedFrom { get; init; }

        /// <summary>Stored before this.</summary>
        public DateTimeOffset? CreatedBefore { get; init; }

        /// <summary>Last changed (moved, renamed, described) at or after this.</summary>
        public DateTimeOffset? UpdatedFrom { get; init; }

        /// <summary>Last changed before this.</summary>
        public DateTimeOffset? UpdatedBefore { get; init; }

        /// <summary>The contents' SHA-256, in hex.</summary>
        public string? Sha256 { get; init; }

        /// <summary>
        /// True for only the files that have a description, false for only those that have none (to find
        /// the files left to describe); null leaves it unchecked.
        /// </summary>
        public bool? HasDescription { get; init; }

        /// <summary>
        /// Taken at or after this, by the time a photo's or video's contents carry (<see cref="FileMetadata.TakenAt"/>).
        /// This and the other metadata criteria match only files the server has read, so never in the
        /// in-memory client, which reads none.
        /// </summary>
        public DateTimeOffset? TakenFrom { get; init; }

        /// <summary>Taken before this.</summary>
        public DateTimeOffset? TakenBefore { get; init; }

        /// <summary>Only files whose contents carry a GPS position; false leaves it unchecked.</summary>
        public bool HasGps { get; init; }

        /// <summary>The fewest seconds a video plays (<see cref="FileMetadata.DurationSeconds"/>).</summary>
        public double? MinDurationSeconds { get; init; }

        /// <summary>The most seconds a video plays (<see cref="FileMetadata.DurationSeconds"/>).</summary>
        public double? MaxDurationSeconds { get; init; }

        /// <summary>The fewest pages a PDF has.</summary>
        public int? MinPageCount { get; init; }

        /// <summary>The most pages a PDF has.</summary>
        public int? MaxPageCount { get; init; }

        /// <summary>Only files someone gave this reaction, whoever it was.</summary>
        public FileReaction? Reaction { get; init; }

        /// <summary>Only files the caller gave this reaction themselves.</summary>
        public FileReaction? MyReaction { get; init; }

        /// <summary>
        /// What the fields plugins declare must meet, every one of them, at most <see cref="MaxPluginFields"/>;
        /// none when empty. A filter on a plugin that is not installed, a field it does not declare or a
        /// condition of another kind than the field's is refused.
        /// </summary>
        /// <remarks>A list rather than <c>[]</c>: the server's query binding fills the collection that is there.</remarks>
        public IReadOnlyList<PluginFieldFilter> PluginFields { get; init; } = new List<PluginFieldFilter>();

        /// <summary>
        /// These criteria checked and put the way they are compared: <see cref="Under"/> always set,
        /// <see cref="Text"/> folded, <see cref="ContentType"/> and <see cref="Sha256"/> lowercase, and
        /// blank text as not set. Durations and page counts are inclusive ranges, and a duration a
        /// finite number of seconds.
        /// </summary>
        /// <exception cref="ArgumentException">A criterion is not allowed, or a range is empty.</exception>
        public FileCriteria NormalizeCriteria()
        {
            if (MinSizeBytes < 0 || MaxSizeBytes < 0)
            {
                throw new ArgumentException("A size cannot be negative.");
            }

            if (MinSizeBytes > MaxSizeBytes)
            {
                throw new ArgumentException("The smallest size is above the largest.");
            }

            if (CreatedFrom >= CreatedBefore || UpdatedFrom >= UpdatedBefore || TakenFrom >= TakenBefore)
            {
                throw new ArgumentException("A time range ends before it starts.");
            }

            if (MinDurationSeconds < 0 || MaxDurationSeconds < 0 || MinPageCount < 0 || MaxPageCount < 0)
            {
                throw new ArgumentException("A duration or page count cannot be negative.");
            }

            if (!double.IsFinite(MinDurationSeconds ?? 0) || !double.IsFinite(MaxDurationSeconds ?? 0))
            {
                throw new ArgumentException("A duration is a number of seconds.");
            }

            if (MinDurationSeconds > MaxDurationSeconds || MinPageCount > MaxPageCount)
            {
                throw new ArgumentException("The smallest duration or page count is above the largest.");
            }

            if ((Reaction is FileReaction reaction && !Enum.IsDefined(reaction)) || (MyReaction is FileReaction myReaction && !Enum.IsDefined(myReaction)))
            {
                throw new ArgumentException("A reaction is none of the kinds there are.");
            }

            if (PluginFields.Count > MaxPluginFields)
            {
                throw new ArgumentException($"A search takes at most {MaxPluginFields} filters on plugins' fields.");
            }

            // As a query string's pluginFields= is bound.
            if (PluginFields.Any(filter => filter == null))
            {
                throw new ArgumentException("A filter on a plugin's field is missing.");
            }

            return new FileCriteria
            {
                Under = Under == null ? ShelfPath.Root : ShelfPath.Normalize(Under),
                Text = string.IsNullOrWhiteSpace(Text) ? null : Fold(Text.Trim()),
                ContentType = NormalizeContentType(ContentType),
                MinSizeBytes = MinSizeBytes,
                MaxSizeBytes = MaxSizeBytes,
                CreatedFrom = CreatedFrom,
                CreatedBefore = CreatedBefore,
                UpdatedFrom = UpdatedFrom,
                UpdatedBefore = UpdatedBefore,
                Sha256 = NormalizeSha256(Sha256),
                HasDescription = HasDescription,
                TakenFrom = TakenFrom,
                TakenBefore = TakenBefore,
                HasGps = HasGps,
                MinDurationSeconds = MinDurationSeconds,
                MaxDurationSeconds = MaxDurationSeconds,
                MinPageCount = MinPageCount,
                MaxPageCount = MaxPageCount,
                Reaction = Reaction,
                MyReaction = MyReaction,
                PluginFields = PluginFields.Select(filter => filter.Normalize()).ToList(),
            };
        }

        /// <summary>
        /// Whether any criterion asks about what a file's contents carry (<see cref="FileMetadata"/>),
        /// which only files the server has read can meet.
        /// </summary>
        public bool AsksForMetadata()
        {
            return TakenFrom != null || TakenBefore != null || HasGps
                || MinDurationSeconds != null || MaxDurationSeconds != null
                || MinPageCount != null || MaxPageCount != null;
        }

        /// <summary>
        /// Text as search compares it: in normalization form C and lowercase by the invariant culture's
        /// rules. Both what is searched for and what is searched pass through it.
        /// </summary>
        public static string Fold(string text)
        {
            return text.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        }

        /// <summary>The one media type asked for, such as <c>application/pdf</c>; null for none or a family. Call it on normalized criteria.</summary>
        /// <remarks>Methods rather than properties, so binding a search from a query string neither offers nor reads them.</remarks>
        public string? ExactMediaType()
        {
            return ContentTypePattern()?.Type;
        }

        /// <summary>What every type of the family asked for starts with, such as <c>image/</c>; null for none or one type. Call it on normalized criteria.</summary>
        public string? MediaTypePrefix()
        {
            return ContentTypePattern()?.Prefix;
        }

        /// <summary>Whether a stored content type is the one <see cref="ContentType"/> asks for. Call it on normalized criteria.</summary>
        public bool MatchesContentType(string storedContentType)
        {
            return ContentTypePattern()?.Includes(ContentTypes.MediaTypeOf(storedContentType)) ?? true;
        }

        /// <summary>The query string's parts for every criterion that is set, escaped.</summary>
        protected List<string> QueryParts()
        {
            List<string> parts = new List<string>();
            AddQueryPart(parts, "under", Under);
            AddQueryPart(parts, "text", Text);
            AddQueryPart(parts, "contentType", ContentType);
            AddQueryPart(parts, "minSizeBytes", MinSizeBytes?.ToString(CultureInfo.InvariantCulture));
            AddQueryPart(parts, "maxSizeBytes", MaxSizeBytes?.ToString(CultureInfo.InvariantCulture));
            AddQueryPart(parts, "createdFrom", CreatedFrom?.ToString("O", CultureInfo.InvariantCulture));
            AddQueryPart(parts, "createdBefore", CreatedBefore?.ToString("O", CultureInfo.InvariantCulture));
            AddQueryPart(parts, "updatedFrom", UpdatedFrom?.ToString("O", CultureInfo.InvariantCulture));
            AddQueryPart(parts, "updatedBefore", UpdatedBefore?.ToString("O", CultureInfo.InvariantCulture));
            AddQueryPart(parts, "sha256", Sha256);
            AddQueryPart(parts, "hasDescription", HasDescription switch { true => "true", false => "false", null => null });
            AddQueryPart(parts, "takenFrom", TakenFrom?.ToString("O", CultureInfo.InvariantCulture));
            AddQueryPart(parts, "takenBefore", TakenBefore?.ToString("O", CultureInfo.InvariantCulture));
            AddQueryPart(parts, "hasGps", HasGps ? "true" : null);
            AddQueryPart(parts, "minDurationSeconds", MinDurationSeconds?.ToString("R", CultureInfo.InvariantCulture));
            AddQueryPart(parts, "maxDurationSeconds", MaxDurationSeconds?.ToString("R", CultureInfo.InvariantCulture));
            AddQueryPart(parts, "minPageCount", MinPageCount?.ToString(CultureInfo.InvariantCulture));
            AddQueryPart(parts, "maxPageCount", MaxPageCount?.ToString(CultureInfo.InvariantCulture));
            AddQueryPart(parts, "reaction", Reaction is FileReaction reaction ? FileReactions.NameOf(reaction) : null);
            AddQueryPart(parts, "myReaction", MyReaction is FileReaction myReaction ? FileReactions.NameOf(myReaction) : null);
            foreach (PluginFieldFilter filter in PluginFields)
            {
                AddQueryPart(parts, "pluginFields", filter.ToString());
            }

            return parts;
        }

        /// <summary>Adds <paramref name="name"/>=<paramref name="value"/>, escaped, when the value is set.</summary>
        protected static void AddQueryPart(List<string> parts, string name, string? value)
        {
            ArgumentNullException.ThrowIfNull(parts);
            if (value != null)
            {
                parts.Add($"{name}={Uri.EscapeDataString(value)}");
            }
        }

        private MediaTypePattern? ContentTypePattern()
        {
            return ContentType == null ? null : MediaTypePattern.Of(ContentType);
        }

        private static string? NormalizeContentType(string? contentType)
        {
            if (string.IsNullOrWhiteSpace(contentType))
            {
                return null;
            }

            string trimmed = contentType.Trim().ToLowerInvariant();
            if (MediaTypePattern.Of(trimmed).Prefix is { } prefix)
            {
                string type = prefix[..^1];
                if (type.Length == 0 || type.Contains('/', StringComparison.Ordinal) || type.Contains(';', StringComparison.Ordinal))
                {
                    throw new ArgumentException($"'{contentType}' is not a media type, nor a type with /*.", nameof(contentType));
                }

                return trimmed;
            }

            return ContentTypes.MediaTypeOf(ContentTypes.Normalize(trimmed));
        }

        private static string? NormalizeSha256(string? sha256)
        {
            if (string.IsNullOrWhiteSpace(sha256))
            {
                return null;
            }

            return ContentHash.Normalize(sha256);
        }
    }
}
