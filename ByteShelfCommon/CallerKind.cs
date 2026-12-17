using System.Text.Json.Serialization;
using ByteShelfCommon.Serialization;

namespace ByteShelfCommon
{
    /// <summary>Whether a signed-in user or a program with a shelf key did something, such as make a link or react to a file.</summary>
    [JsonConverter(typeof(CamelCaseEnumConverter<CallerKind>))]
    public enum CallerKind
    {
        /// <summary>A signed-in user.</summary>
        User,

        /// <summary>A program with one of the shelf's keys.</summary>
        Key,
    }
}
