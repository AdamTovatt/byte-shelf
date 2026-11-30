using ByteShelfCommon;

namespace ByteShelf.Server.Shares.Models
{
    /// <summary>
    /// What plugins found in the contents of a file a share link reaches, for the page's viewers: their readers'
    /// documents alone, which are made from the contents the link's holder may read anyway. Nothing of what the
    /// server read of the contents (when or where a photo was taken, the camera), nor of what plugins keep about
    /// the file itself for the shelf's people.
    /// </summary>
    public sealed class SharedFileDocuments
    {
        /// <summary>Each installed plugin's document about the contents, by its id; a plugin that has none is left out.</summary>
        public required IReadOnlyDictionary<string, PluginDocument> Contents { get; init; }
    }
}
