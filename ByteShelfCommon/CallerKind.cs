using System.Text.Json.Serialization;
using ByteShelfCommon.Serialization;

namespace ByteShelfCommon
{
    /// <summary>Whether a signed-in user or a program with a shelf key did something, such as make a link or react to a file.</summary>
    /// <remarks>
    /// Who a record can name, which is not who can call the server (the server's own <c>ShelfCallerKind</c>), however many
    /// values they share: a kind of caller that no record names, such as one for a way of signing in, never appears here,
    /// so the two stay apart.
    /// </remarks>
    [JsonConverter(typeof(CamelCaseEnumConverter<CallerKind>))]
    public enum CallerKind
    {
        /// <summary>A signed-in user.</summary>
        User,

        /// <summary>A program with one of the shelf's keys.</summary>
        Key,
    }
}
