using ByteShelfCommon;

namespace ByteShelf.Tools
{
    /// <summary>What a share link opens as, written as a person or an agent would: page or file.</summary>
    internal static class LinkOpens
    {
        /// <summary>What <paramref name="text"/> names, or null for none (a file's link opens as the file, a folder's as a page).</summary>
        /// <exception cref="UsageException">It is neither page nor file.</exception>
        public static ShareOpens? Parse(string? text)
        {
            return text?.Trim().ToLowerInvariant() switch
            {
                null => null,
                "page" => ShareOpens.Page,
                "file" => ShareOpens.File,
                _ => throw new UsageException($"'{text}' is not what a link opens as: give page or file."),
            };
        }
    }
}
