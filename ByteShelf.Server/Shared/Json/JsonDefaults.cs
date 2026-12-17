using System.Text.Json;
using System.Text.Json.Serialization;

namespace ByteShelf.Server.Shared.Json
{
    /// <summary>
    /// The single home for the app's JSON conventions. MVC's serializer picks them up via
    /// <see cref="Configure"/> in Program.cs; hand-serialized payloads (the exception middleware,
    /// the SSE stream) use <see cref="CamelCase"/>, and a request body read by hand <see cref="RequestBody"/>.
    /// Every path shares the same converters, so a payload reads and serializes identically wherever it is.
    /// </summary>
    public static class JsonDefaults
    {
        public static readonly JsonSerializerOptions CamelCase = CreateCamelCase();

        /// <summary>
        /// Reads a request body as MVC does (Web defaults: names in any case, numbers from strings), for a body
        /// read by hand, such as the one a library hands on.
        /// </summary>
        public static readonly JsonSerializerOptions RequestBody = CreateRequestBody();

        /// <summary>
        /// Applies the shared converters to an existing options instance (MVC already camelCases
        /// property names by default; only the converters need adding there).
        /// </summary>
        public static void Configure(JsonSerializerOptions options)
        {
            options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        }

        private static JsonSerializerOptions CreateRequestBody()
        {
            JsonSerializerOptions options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            Configure(options);
            return options;
        }

        private static JsonSerializerOptions CreateCamelCase()
        {
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            };
            Configure(options);
            return options;
        }
    }
}
