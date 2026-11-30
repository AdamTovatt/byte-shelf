using System.Text.Json.Serialization;
using ByteShelfCommon.Serialization;

namespace ByteShelfCommon
{
    /// <summary>What a share link answers when it is opened, chosen when it is made.</summary>
    [JsonConverter(typeof(CamelCaseEnumConverter<ShareOpens>))]
    public enum ShareOpens
    {
        /// <summary>
        /// A ByteShelf page that shows the file in the web UI's viewers with a Download button, or lets
        /// the holder browse a folder and view and download what is in it. Every folder link opens so.
        /// </summary>
        Page,

        /// <summary>The file's contents themselves, for a program or an agent to fetch, or a browser to show or save.</summary>
        File,
    }
}
