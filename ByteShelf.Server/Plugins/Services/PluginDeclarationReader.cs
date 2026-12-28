using System.Text.Json;
using ByteShelfCommon;
using EasyReasy.Plugins;

namespace ByteShelf.Server.Plugins.Services
{
    /// <summary>Reads what a <c>plugin.json</c> says of a plugin's metadata: the fields it declares.</summary>
    internal static class PluginDeclarationReader
    {
        /// <exception cref="PluginRefusedException">The fields are not written as fields are, or one is not allowed.</exception>
        public static PluginDeclaration Read(JsonElement manifest, PluginIdentity identity)
        {
            try
            {
                return new PluginDeclaration(identity.Id, identity.Name, Fields(manifest));
            }
            catch (ArgumentException exception)
            {
                // Its message is the reason, a sentence.
                throw new PluginRefusedException(exception.Message, exception);
            }
        }

        /// <summary>The fields the plugin declares; none when the file does not say.</summary>
        private static IReadOnlyList<PluginField> Fields(JsonElement json)
        {
            if (!json.TryGetProperty("fields", out JsonElement fields))
            {
                return [];
            }

            return fields.ValueKind == JsonValueKind.Array && fields.EnumerateArray().All(field => field.ValueKind == JsonValueKind.Object)
                ? fields.EnumerateArray().Select(Field).ToList()
                : throw new PluginRefusedException("Its fields must be a list of objects.");
        }

        private static PluginField Field(JsonElement json)
        {
            string name = Text(json, "name") ?? throw new PluginRefusedException("One of its fields has no name.");
            return new PluginField(
                name,
                Text(json, "label") ?? string.Empty,
                Choice<PluginFieldKind>(json, name, "kind"),
                Choice<PluginDocumentSubject>(json, name, "document"),
                Flag(json, name, "searched"),
                Flag(json, name, "listed"));
        }

        /// <summary>The value the text under <paramref name="property"/> of the field <paramref name="field"/> names, written as the API writes it.</summary>
        private static T Choice<T>(JsonElement json, string field, string property)
            where T : struct, Enum
        {
            Dictionary<string, T> choices = Enum.GetValues<T>().ToDictionary(value => JsonSerializer.SerializeToElement(value).GetString()!, StringComparer.Ordinal);
            return Text(json, property) is { } text && choices.TryGetValue(text, out T choice)
                ? choice
                : throw new PluginRefusedException($"The {property} of its field '{field}' must be one of: {string.Join(", ", choices.Keys)}.");
        }

        /// <summary>What <paramref name="property"/> of the field <paramref name="field"/> says; false when it is left out.</summary>
        private static bool Flag(JsonElement json, string field, string property)
        {
            if (!json.TryGetProperty(property, out JsonElement value))
            {
                return false;
            }

            return value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.GetBoolean()
                : throw new PluginRefusedException($"The {property} of its field '{field}' must be true or false.");
        }

        /// <summary>The text under <paramref name="property"/>; null when there is none, or it is blank or not text. As EasyReasy.Plugins, which keeps its own to itself, reads a name.</summary>
        private static string? Text(JsonElement json, string property)
        {
            return json.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
                ? value.GetString()
                : null;
        }
    }
}
