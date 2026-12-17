using System.Text.Json.Serialization;
using ByteShelfCommon.Serialization;

namespace ByteShelfCommon
{
    /// <summary>Whether a signed-in user or a program with a shelf key gave a reaction; a connection reacts as its user.</summary>
    [JsonConverter(typeof(CamelCaseEnumConverter<ReactorKind>))]
    public enum ReactorKind
    {
        /// <summary>A signed-in user.</summary>
        User,

        /// <summary>A program with one of the shelf's keys.</summary>
        Key,
    }
}
