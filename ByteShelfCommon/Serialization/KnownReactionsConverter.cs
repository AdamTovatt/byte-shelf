using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ByteShelfCommon.Serialization
{
    /// <summary>
    /// Reads a list of a file's reactions, leaving out the items that name a kind this version does not know, of reaction
    /// or of reactor, so a kind a later server adds never fails a list an older client reads. Every other item is read
    /// as its type always is, and an item that is wrong in any other way still fails. Writes every item.
    /// </summary>
    /// <remarks>
    /// A client may be older than its server, so only what the server answers is read this way. What a client sends,
    /// such as <see cref="SetReactionsRequest"/>, is read strictly, so a kind the server does not know is refused rather
    /// than dropped.
    /// </remarks>
    /// <typeparam name="TItem">The items' type.</typeparam>
    public sealed class KnownReactionsConverter<TItem> : JsonConverter<IReadOnlyList<TItem>>
        where TItem : IReactionItem
    {
        /// <summary>The properties a reaction item names a kind in, each with the kinds' names this version knows; an item may lack any.</summary>
        private static readonly (string Property, HashSet<string> Known)[] Kinds =
        [
            (nameof(IReactionItem.Reaction), NamesOf<FileReaction>()),
            (nameof(GivenReaction.ReactorKind), NamesOf<ReactorKind>()),
        ];

        /// <inheritdoc />
        public override IReadOnlyList<TItem>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException($"The {typeof(TItem).Name} items are not a list.");
            }

            JsonTypeInfo<TItem> item = ItemOf(options);
            List<TItem> read = new List<TItem>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                JsonElement element = JsonElement.ParseValue(ref reader);
                if (NamesAnUnknownKind(element, options))
                {
                    continue;
                }

                read.Add(element.Deserialize(item) ?? throw new JsonException($"A {typeof(TItem).Name} is null."));
            }

            return read;
        }

        /// <inheritdoc />
        public override void Write(Utf8JsonWriter writer, IReadOnlyList<TItem> value, JsonSerializerOptions options)
        {
            JsonTypeInfo<TItem> item = ItemOf(options);
            writer.WriteStartArray();
            foreach (TItem each in value)
            {
                JsonSerializer.Serialize(writer, each, item);
            }

            writer.WriteEndArray();
        }

        private static JsonTypeInfo<TItem> ItemOf(JsonSerializerOptions options)
        {
            return (JsonTypeInfo<TItem>)options.GetTypeInfo(typeof(TItem));
        }

        /// <summary>Whether the item names a kind, in any of <see cref="Kinds"/>' properties, by a name this version does not know.</summary>
        private static bool NamesAnUnknownKind(JsonElement element, JsonSerializerOptions options)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (JsonProperty property in element.EnumerateObject())
            {
                foreach ((string name, HashSet<string> known) in Kinds)
                {
                    if (string.Equals(property.Name, options.PropertyNamingPolicy?.ConvertName(name) ?? name, StringComparison.OrdinalIgnoreCase)
                        && property.Value.ValueKind == JsonValueKind.String
                        && !known.Contains(property.Value.GetString()!))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>The names <typeparamref name="TEnum"/>'s values are read by, whatever their case; not numbers.</summary>
        private static HashSet<string> NamesOf<TEnum>()
            where TEnum : struct, Enum
        {
            return Enum.GetNames<TEnum>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }
}
