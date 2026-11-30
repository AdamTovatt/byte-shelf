using System.Text.Json.Serialization;
using ByteShelfCommon.Serialization;

namespace ByteShelfCommon
{
    /// <summary>What a share link shares: one file, or a folder with everything under it.</summary>
    [JsonConverter(typeof(CamelCaseEnumConverter<SharedEntryKind>))]
    public enum SharedEntryKind
    {
        /// <summary>One file, by id.</summary>
        File,

        /// <summary>A folder, by id, with whatever is under it each time the link is used.</summary>
        Folder,
    }
}
