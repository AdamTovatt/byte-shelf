using System.Text.Json;
using ByteShelf.Server.Tests.TestUtilities;

namespace ByteShelf.Server.Tests.Links
{
    /// <summary>
    /// The API description of the shelf's list of links, which the web client's types are generated from: each
    /// link one of its kinds, told apart by <c>kind</c> as the JSON is.
    /// </summary>
    public sealed class LinksApiDescriptionTests : IAsyncLifetime
    {
        private ServerTestHost _host = null!;
        private JsonDocument _document = null!;

        public async Task InitializeAsync()
        {
            _host = await ServerTestHost.StartAsync();
            _document = JsonDocument.Parse(await _host.AnonymousClient.GetStringAsync("/swagger/v1/swagger.json"));
        }

        public async Task DisposeAsync()
        {
            _document.Dispose();
            await _host.DisposeAsync();
        }

        [Fact]
        public void LinksList_IsOneOfEachKind()
        {
            JsonElement items = _document.RootElement.GetProperty("paths").GetProperty("/api/shelves/{shelf}/links").GetProperty("get")
                .GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("items");

            Assert.Equal(
                new[] { "#/components/schemas/ShareLinkListing", "#/components/schemas/UploadLinkListing" },
                items.GetProperty("oneOf").EnumerateArray().Select(kind => kind.GetProperty("$ref").GetString()));
        }

        [Fact]
        public void ShelfLink_IsToldApartByKind()
        {
            JsonElement discriminator = Schema("ShelfLink").GetProperty("discriminator");

            Assert.Equal("kind", discriminator.GetProperty("propertyName").GetString());
            Assert.Equal(
                new Dictionary<string, string?> { ["share"] = "#/components/schemas/ShareLinkListing", ["upload"] = "#/components/schemas/UploadLinkListing" },
                discriminator.GetProperty("mapping").EnumerateObject().ToDictionary(kind => kind.Name, kind => kind.Value.GetString()));
        }

        [Theory]
        [InlineData("ShareLinkListing", new[] { "entry", "entryId", "opens", "path" })]
        [InlineData("UploadLinkListing", new[] { "path", "overwrite", "description" })]
        public void EachKind_IsALinkWithItsOwnFields(string kind, string[] fields)
        {
            JsonElement schema = Schema(kind);

            Assert.Equal("#/components/schemas/ShelfLink", schema.GetProperty("allOf")[0].GetProperty("$ref").GetString());
            Assert.Equal(fields, schema.GetProperty("properties").EnumerateObject().Select(field => field.Name));
        }

        private JsonElement Schema(string name)
        {
            return _document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(name);
        }
    }
}
