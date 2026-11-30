using System.Text.Json.Serialization;
using ByteShelfCommon.Serialization;

namespace ByteShelfCommon
{
    /// <summary>What a link does.</summary>
    [JsonConverter(typeof(CamelCaseEnumConverter<ShelfLinkKind>))]
    public enum ShelfLinkKind
    {
        /// <summary>Shares a file or a folder: a <see cref="ShareLink"/>.</summary>
        Share,

        /// <summary>Stores one file at a path: an <see cref="UploadLink"/>.</summary>
        Upload,
    }
}
