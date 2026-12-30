using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ByteShelf.Server.Metadata.Repositories;
using ByteShelf.Server.Metadata.Services;
using ByteShelf.Server.Plugins;
using ByteShelf.Server.Plugins.Models;
using ByteShelf.Server.Plugins.Processes;
using ByteShelf.Server.Plugins.Services;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfCommon;
using EasyReasy.Database.Mapping;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ByteShelf.Server.Tests.Plugins
{
    /// <summary>A server with plugins, over HTTP.</summary>
    public sealed class PluginEndpointTests : IDisposable
    {
        private readonly TestPlugins _plugins = new TestPlugins();

        [Fact]
        public async Task List_WithoutPlugins_IsEmpty()
        {
            await using ServerTestHost host = await ServerTestHost.StartAsync();

            PluginList? list = await host.AdminClient.GetFromJsonAsync<PluginList>("/api/plugins");

            Assert.Empty(list!.Plugins);
            Assert.Empty(list.Skipped!);
        }

        [Fact]
        public async Task List_SignedOut_IsRefused()
        {
            await using ServerTestHost host = await ServerTestHost.StartAsync();

            Assert.Equal(HttpStatusCode.Unauthorized, (await host.AnonymousClient.GetAsync("/api/plugins")).StatusCode);
        }

        [Fact]
        public async Task List_ForAdminsAlone_HasWhatWasSkipped()
        {
            _plugins.Add("markdown", TestPlugins.Manifest("markdown"));
            string broken = _plugins.Add("broken", null);
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            using HttpClient key = await host.CreateKeyClientAsync("docs", ShelfPermission.Read);

            PluginList? admins = await host.AdminClient.GetFromJsonAsync<PluginList>("/api/plugins");
            Assert.Equal(("markdown", "Test markdown", "1.2.3"), Assert.Single(admins!.Plugins.Select(plugin => (plugin.Id, plugin.Name, plugin.Version))));
            Assert.Equal((broken, "It has no plugin.json."), Assert.Single(admins.Skipped!.Select(plugin => (plugin.Folder, plugin.Reason))));

            foreach (HttpClient client in new[] { host.MemberClient, key })
            {
                PluginList? others = await client.GetFromJsonAsync<PluginList>("/api/plugins");
                Assert.Single(others!.Plugins);
                Assert.Null(others.Skipped);
            }
        }

        [Fact]
        public async Task List_OfWhatWasSkipped_SaysWhatIsKnownOfItAndWhy()
        {
            string old = _plugins.Add("old", TestPlugins.Manifest("old", api: 0));
            string unknown = _plugins.Add("unknown", null);
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);

            JsonNode list = JsonNode.Parse(await host.AdminClient.GetStringAsync("/api/plugins"))!;

            JsonArray expected =
            [
                new JsonObject { ["folder"] = old, ["id"] = "old", ["name"] = "Test old", ["version"] = "1.2.3", ["reason"] = $"It is for plugin api 0, and this server's is {PluginApi.Version}." },
                new JsonObject { ["folder"] = unknown, ["id"] = null, ["name"] = null, ["version"] = null, ["reason"] = "It has no plugin.json." },
            ];
            Assert.Equal(expected.ToJsonString(), list["skipped"]!.ToJsonString());
        }

        [Fact]
        public async Task Assets_AreServedForGood()
        {
            string folder = _plugins.Add("markdown", TestPlugins.Manifest("markdown"));
            TestPlugins.Write(folder, "ui/plugin.js", "export default 1;");
            TestPlugins.Write(folder, "ui/plugin.css", "a {}");
            TestPlugins.Write(folder, "ui/data/table.bcmap", "table");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            PluginView plugin = Assert.Single((await host.MemberClient.GetFromJsonAsync<PluginList>("/api/plugins"))!.Plugins);

            Assert.Matches("^/plugins/markdown/[0-9a-f]{32}/plugin\\.js$", plugin.ModuleUrl);
            HttpResponseMessage module = await host.AnonymousClient.GetAsync(plugin.ModuleUrl);
            Assert.Equal("export default 1;", await module.Content.ReadAsStringAsync());
            Assert.Equal("text/javascript", module.Content.Headers.ContentType?.MediaType);
            Assert.Equal((true, TimeSpan.FromDays(365)), (module.Headers.CacheControl!.Public, module.Headers.CacheControl.MaxAge));
            Assert.Contains(module.Headers.CacheControl.Extensions, extension => extension.Name == "immutable");

            Assert.Equal("text/css", (await host.AnonymousClient.GetAsync(plugin.StylesheetUrl)).Content.Headers.ContentType?.MediaType);
            string table = plugin.ModuleUrl!.Replace("plugin.js", "data/table.bcmap", StringComparison.Ordinal);
            Assert.Equal("table", await host.AnonymousClient.GetStringAsync(table));
        }

        [Fact]
        public async Task Assets_WithoutAModule_AreNotServed()
        {
            string folder = _plugins.Add("server-only", TestPlugins.Manifest("server-only"));
            TestPlugins.Write(folder, "ui/plugin.css", "a {}");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);

            PluginView plugin = Assert.Single((await host.MemberClient.GetFromJsonAsync<PluginList>("/api/plugins"))!.Plugins);

            Assert.Null(plugin.ModuleUrl);
            Assert.Null(plugin.StylesheetUrl);
        }

        [Fact]
        public async Task List_AModuleWithoutAStylesheet_NamesNone()
        {
            TestPlugins.Write(_plugins.Add("markdown", TestPlugins.Manifest("markdown")), "ui/plugin.js", "export default 1;");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);

            PluginView plugin = Assert.Single((await host.MemberClient.GetFromJsonAsync<PluginList>("/api/plugins"))!.Plugins);

            Assert.NotNull(plugin.ModuleUrl);
            Assert.Null(plugin.StylesheetUrl);
        }

        [Fact]
        public async Task SharedModules_ThroughAPageLink_AreWhereTheModulesAreAndNameNoVersion()
        {
            TestPlugins.Write(_plugins.Add("markdown", TestPlugins.Manifest("markdown")), "ui/plugin.js", "export default 1;");
            _plugins.Add("headless", TestPlugins.Manifest("headless"));
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            await host.PutAsAdminAsync("docs", "/a.txt", "a"u8.ToArray(), "text/plain");
            string code = ServerTestHost.SecretOf((await host.ShareAsAdminAsync("docs", "/a.txt", "page")).Url);
            PluginView signedIn = Assert.Single((await host.MemberClient.GetFromJsonAsync<PluginList>("/api/plugins"))!.Plugins, plugin => plugin.Id == "markdown");

            string json = await host.AnonymousClient.GetStringAsync($"/api/shares/{code}/plugins");
            PluginModule module = Assert.Single(JsonSerializer.Deserialize<PluginModules>(json, JsonSerializerOptions.Web)!.Plugins);

            Assert.Equal(("markdown", signedIn.ModuleUrl, (string?)null), (module.Id, module.ModuleUrl, module.StylesheetUrl));
            Assert.DoesNotContain(signedIn.Version, json, StringComparison.Ordinal);
            Assert.DoesNotContain("version", json, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(HttpStatusCode.OK, (await host.AnonymousClient.GetAsync(module.ModuleUrl)).StatusCode);
        }

        [Fact]
        public async Task SharedModules_ThroughACodeThatNamesNoLink_AreNotFound()
        {
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);

            HttpResponseMessage response = await host.AnonymousClient.GetAsync($"/api/shares/{ServerTestHost.NoSuchShareCode}/plugins");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        public async Task Controllers_AnswerUnderTheirPluginsAddressWhateverTheyDeclare()
        {
            _plugins.AddServerPlugin("first");
            _plugins.AddServerPlugin("second");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);

            List<string> routes = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()?.ControllerTypeInfo.Namespace == "ByteShelf.Server.Tests.Plugin")
                .Select(endpoint => endpoint.RoutePattern.RawText!.TrimStart('/'))
                .ToList();
            string[] declared = ["api/shelves", "api/shelves/relative", "api/shelves/write", "api/version/current", "absolute", "bare", "api/escaped/it"];
            Assert.Equal(
                new[] { "first", "second" }.SelectMany(id => declared.Select(route => $"api/plugins/{id}/{route}")).Order(StringComparer.Ordinal),
                routes.Order(StringComparer.Ordinal));

            Assert.Equal("absolute", await host.AnonymousClient.GetStringAsync("/api/plugins/first/absolute"));
            Assert.Equal("bare", await host.AnonymousClient.GetStringAsync("/api/plugins/second/bare"));
            Assert.Equal("escaped", await host.AnonymousClient.GetStringAsync("/api/plugins/second/api/escaped/it"));
            Assert.Equal(HttpStatusCode.NotFound, (await host.AnonymousClient.GetAsync("/api/escaped/it")).StatusCode);
            Assert.Contains("versionId", await host.AnonymousClient.GetStringAsync("/api/version/current"), StringComparison.Ordinal);
        }

        [Fact]
        public async Task Controllers_AreGuardedAsTheServersOwnAre()
        {
            _plugins.AddServerPlugin("server");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            using HttpClient key = await host.CreateKeyClientAsync("docs", ShelfPermission.ReadWrite);

            Assert.Equal(HttpStatusCode.Unauthorized, (await host.AnonymousClient.GetAsync("/api/plugins/server/api/shelves")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await key.GetAsync("/api/plugins/server/api/shelves")).StatusCode);
            Assert.Equal("guarded", await host.MemberClient.GetStringAsync("/api/plugins/server/api/shelves"));
        }

        [Fact]
        public async Task Controllers_RefuseWritesOnAReplica()
        {
            _plugins.AddServerPlugin("server");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            const string write = "/api/plugins/server/api/shelves/write";
            Assert.Equal(HttpStatusCode.OK, (await host.MemberClient.PostAsync(write, null)).StatusCode);

            await TestReplicas.MarkAsReplicaAsync(host.Services);

            Assert.Equal(HttpStatusCode.Conflict, (await host.MemberClient.PostAsync(write, null)).StatusCode);
        }

        [Fact]
        public async Task Controllers_AreLeftOutOfTheOpenApiDocument()
        {
            _plugins.AddServerPlugin("server");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);

            string document = await host.AnonymousClient.GetStringAsync("/swagger/v1/swagger.json");

            Assert.Contains("/api/plugins\"", document, StringComparison.Ordinal);
            Assert.DoesNotContain("/api/plugins/", document, StringComparison.Ordinal);
            Assert.DoesNotContain("Greeting", document, StringComparison.Ordinal);
        }

        [Fact]
        public async Task StartAsync_WithAPluginThatFails_StillServes()
        {
            _plugins.AddFailingServerPlugin("failing");

            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);

            PluginList? list = await host.AdminClient.GetFromJsonAsync<PluginList>("/api/plugins");
            Assert.Equal("failing", Assert.Single(list!.Skipped!).Id);
            Assert.Equal(HttpStatusCode.NotFound, (await host.AnonymousClient.GetAsync("/api/plugins/failing/bare")).StatusCode);
        }

        [Fact]
        public async Task DeclaredFields_OfALoadedPlugin_AreKeptAndFound()
        {
            _plugins.Add("notes", TestPlugins.Manifest("notes", fields: """[{ "name": "caption", "label": "Caption", "kind": "text", "document": "file", "searched": true }]"""));
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            await host.PutAsAdminAsync("docs", "/a.txt", "a"u8.ToArray(), "text/plain");
            await host.PutAsAdminAsync("docs", "/b.txt", "b"u8.ToArray(), "text/plain");
            SetPluginMetadataRequest write = new SetPluginMetadataRequest { Document = PluginDocument.Parse("""{ "caption": "Ett äpple" }""") };

            HttpResponseMessage written = await host.AdminClient.PutAsJsonAsync("/api/shelves/docs/files/plugin-metadata?path=/a.txt&plugin=notes", write);

            Assert.Equal(HttpStatusCode.OK, written.StatusCode);
            foreach (string criteria in new[] { "text=äpple", "pluginFields=notes.caption" })
            {
                FileSearchResults? found = await host.AdminClient.GetFromJsonAsync<FileSearchResults>($"/api/shelves/docs/search?{criteria}");
                Assert.Equal("/a.txt", Assert.Single(found!.Files).Path);
            }

            FileMetadata? metadata = await host.AdminClient.GetFromJsonAsync<FileMetadata>("/api/shelves/docs/files/metadata?path=/a.txt");
            Assert.Equal("Test notes", metadata!.Plugins["notes"].Name);
            Assert.Equal(["Caption"], metadata.Plugins["notes"].Fields.Select(field => field.Label));
        }

        [Fact]
        public async Task PluginMetadata_OfASkippedPlugin_IsNotFound()
        {
            _plugins.Add("skipped", TestPlugins.Manifest("skipped", api: 0));
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            await host.PutAsAdminAsync("docs", "/a.txt", "a"u8.ToArray(), "text/plain");

            HttpResponseMessage refused = await host.AdminClient.PutAsJsonAsync(
                "/api/shelves/docs/files/plugin-metadata?path=/a.txt&plugin=skipped", new SetPluginMetadataRequest { Document = PluginDocument.Parse("{}") });

            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        }

        [Fact]
        public async Task AReader_OfALoadedPlugin_ReadsTheTypesItTakesAtItsVersion()
        {
            _plugins.AddReadingServerPlugin("reading", "3 text/plain text/html");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            ShelfFile file = await host.PutAsAdminAsync("docs", "/a.txt", "Ett äpple"u8.ToArray(), "text/plain");
            await host.PutAsAdminAsync("docs", "/a.html", "Html"u8.ToArray(), "text/html");
            await host.PutAsAdminAsync("docs", "/a.css", "Css"u8.ToArray(), "text/css");

            await host.Services.ReadPluginMetadataAsync();

            Assert.Equal(["reading: Ett äpple"], await ReadWordsAsync(host, "/a.txt"));
            Assert.Equal(["reading: Html"], await ReadWordsAsync(host, "/a.html"));
            Assert.Empty(await ReadWordsAsync(host, "/a.css"));
            Assert.Equal(3, await ReadReaderVersionAsync(host, file.Sha256));
        }

        [Fact]
        public async Task Readers_OfTwoLoadedPlugins_BothRead()
        {
            _plugins.AddReadingServerPlugin("first", "1 text/plain");
            _plugins.AddReadingServerPlugin("second", "1 text/plain");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            await host.PutAsAdminAsync("docs", "/a.txt", "a"u8.ToArray(), "text/plain");

            await host.Services.ReadPluginMetadataAsync();

            Assert.Equal(["first: a", "second: a"], (await ReadWordsAsync(host, "/a.txt")).Order());
        }

        [Fact]
        public async Task AReaderThatCannotBeMade_IsLoggedAndLeavesWhatItWouldRead()
        {
            RecordingLogger<PluginMetadataReading> logger = new RecordingLogger<PluginMetadataReading>();
            PassLogger<PluginMetadataReadingWorker> passes = new PassLogger<PluginMetadataReadingWorker>();
            await using ServerTestHost host = await StartWithAnUnmadeReaderAsync(services => services
                .AddSingleton<ILogger<PluginMetadataReading>>(logger)
                .AddSingleton<ILogger<PluginMetadataReadingWorker>>(passes));
            await passes.Finished(1).WaitAsync(TestReadLimits.Real);

            // The server's own pass, so that no other logs or reads beside it.
            ShelfFile stored = await host.PutAsAdminAsync("docs", "/a.txt", "Ett äpple"u8.ToArray(), "text/plain");
            await passes.Finished(2).WaitAsync(TestReadLimits.Real);

            Assert.Equal(["healthy: Ett äpple"], await ReadWordsAsync(host, "/a.txt"));
            await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
            IContentPluginMetadataRepository repository = scope.ServiceProvider.GetRequiredService<IContentPluginMetadataRepository>();
            Assert.Equal([stored.Sha256], await repository.GetUnreadAsync("reading", 1, MediaTypeSet.Of("text/plain"), null, 10));
            Assert.Equal(
                ["The reader of reading could not run, and is tried again by the next pass: its reader could not be made: It was told to fail."], logger.Messages);
        }

        [Fact]
        public async Task AReader_OfAnotherVersionThanWhenTheServerStarted_LeavesWhatItWouldRead()
        {
            string folder = _plugins.AddReadingServerPlugin("reading", "1 text/plain");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            await host.PutAsAdminAsync("docs", "/a.txt", "a"u8.ToArray(), "text/plain");
            await File.WriteAllTextAsync(Path.Combine(folder, "readers"), "2 text/plain");

            await host.Services.ReadPluginMetadataAsync();

            Assert.Empty(await ReadWordsAsync(host, "/a.txt"));
            Assert.Equal(
                [("reading", "Its reader of files' contents could not run, so it reads nothing until it can: it is another version than when the server started.")],
                await ReadProblemsAsync(host.AdminClient));
        }

        [Fact]
        public async Task List_ForAdminsAlone_SaysWhyAReaderReadsNothing()
        {
            await using ServerTestHost host = await StartWithAnUnmadeReaderAsync();
            await host.PutAsAdminAsync("docs", "/a.txt", "a"u8.ToArray(), "text/plain");
            await host.Services.ReadPluginMetadataAsync();

            string problem = "Its reader of files' contents could not run, so it reads nothing until it can: its reader could not be made: It was told to fail.";
            Assert.Equal([("healthy", null), ("reading", problem)], await ReadProblemsAsync(host.AdminClient));
            Assert.Equal([("healthy", null), ("reading", null)], await ReadProblemsAsync(host.MemberClient));
        }

        [Fact]
        public async Task List_ForAdminsAlone_SaysWhyAHostedServiceDoesNotRun()
        {
            _plugins.AddServerPluginWithAFailingHostedService("failing");
            _plugins.AddServerPlugin("healthy");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);

            PluginList? admins = await host.AdminClient.GetFromJsonAsync<PluginList>("/api/plugins");
            Assert.Equal(["failing", "healthy"], admins!.Plugins.Select(plugin => plugin.Id));
            Assert.Equal(["Its background service FailingHostedService could not be started: It was told to fail."], admins.Plugins[0].HostedServiceProblems!);
            Assert.Empty(admins.Plugins[1].HostedServiceProblems!);

            PluginList? members = await host.MemberClient.GetFromJsonAsync<PluginList>("/api/plugins");
            Assert.All(members!.Plugins, plugin => Assert.Null(plugin.HostedServiceProblems));
        }

        [Fact]
        public async Task AMaker_OfALoadedPlugin_MakesTheTypesItTakesAtItsVersion()
        {
            _plugins.AddMakingServerPlugin("making", "3 text/plain");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            ShelfFile file = await host.PutAsAdminAsync("docs", "/a.txt", "Ett äpple"u8.ToArray(), "text/plain");
            await host.PutAsAdminAsync("docs", "/a.css", "Css"u8.ToArray(), "text/css");

            HttpResponseMessage made = await host.AdminClient.GetAsync("/api/shelves/docs/files/derived?path=/a.txt&kind=thumbnail");

            Assert.Equal("ETT ÄPPLE", await made.Content.ReadAsStringAsync());
            Assert.Equal($"\"thumbnail-{file.Sha256}-making-3\"", made.Headers.ETag?.ToString());
            Assert.Equal(HttpStatusCode.NotFound, (await host.AdminClient.GetAsync("/api/shelves/docs/files/derived?path=/a.txt&kind=preview")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await host.AdminClient.GetAsync("/api/shelves/docs/files/derived?path=/a.css&kind=thumbnail")).StatusCode);
        }

        [Theory]
        [InlineData("1 text/plain", "2 text/html")]
        [InlineData("1 no-type")]
        public async Task AMakerRegisteredAsItMayNotBe_RefusesThePlugin(params string[] makers)
        {
            _plugins.AddMakingServerPlugin("making", makers);
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);

            PluginList? list = await host.AdminClient.GetFromJsonAsync<PluginList>("/api/plugins");

            Assert.Empty(list!.Plugins);
            Assert.Equal("making", Assert.Single(list.Skipped!).Id);
        }

        [Fact]
        public async Task AReader_AskedForContentsOnlyAnEncryptedFileHoldsByNow_IsNotGivenThem()
        {
            _plugins.AddReadingServerPlugin("reading", "1 text/plain");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            byte[] bytes = "age-encryption.org/v1\nencrypted"u8.ToArray();
            ShelfFile file = await host.PutAsAdminAsync("docs", "/a.bin", bytes, "application/octet-stream");
            using ByteArrayContent encrypted = new ByteArrayContent(bytes);
            (await host.AdminClient.PutAsync($"/api/shelves/docs/content/swap?id={file.Id}&sha256={file.Sha256}&encrypted=true", encrypted)).EnsureSuccessStatusCode();

            PluginReading reading = await Assert.Single(host.Services.GetRequiredService<IPluginReaders>().All).Read(file.Sha256, CancellationToken.None);

            Assert.IsType<PluginReading.NotRead>(reading);
            Assert.Empty(WorkFolder.Find(host.TestRoot.Root));
        }

        [Fact]
        public async Task AReader_ThatReadAFileSinceEncrypted_LeavesNothingOfItOnDisk()
        {
            _plugins.AddReadingServerPlugin("reading", "1 text/plain");
            await using ServerTestHost host = await ServerTestHost.StartAsync(pluginsPath: _plugins.Path);
            await host.CreateShelfAsync("docs");
            ShelfFile file = await host.PutAsAdminAsync("docs", "/a.txt", "a secret"u8.ToArray(), "text/plain");
            await host.Services.ReadPluginMetadataAsync();
            Assert.Equal(["reading: a secret"], await ReadWordsAsync(host, "/a.txt"));
            WorkFolder folder = Assert.Single(WorkFolder.Find(host.TestRoot.Root), each => each.GetContents().Contains(file.Sha256));

            using StringContent encrypted = new StringContent("age-encryption.org/v1\nencrypted");
            (await host.AdminClient.PutAsync($"/api/shelves/docs/content/swap?id={file.Id}&sha256={file.Sha256}&encrypted=true", encrypted)).EnsureSuccessStatusCode();

            Assert.False(Directory.Exists(folder.Path));
            Assert.Empty(WorkFolder.Find(host.TestRoot.Root));
            Assert.Empty(await ReadWordsAsync(host, "/a.txt"));
        }

        public void Dispose()
        {
            _plugins.Dispose();
        }

        /// <summary>A server with the shelf "docs" and two reading plugins: "reading", whose reader cannot be made, and "healthy".</summary>
        private async Task<ServerTestHost> StartWithAnUnmadeReaderAsync(Action<IServiceCollection>? configureServices = null)
        {
            TestPlugins.Write(_plugins.AddReadingServerPlugin("reading", "1 text/plain"), "fail-reader", string.Empty);
            _plugins.AddReadingServerPlugin("healthy", "1 text/plain");
            ServerTestHost host = await ServerTestHost.StartAsync(configureServices, _plugins.Path);
            await host.CreateShelfAsync("docs");
            return host;
        }

        /// <summary>Each plugin with what is wrong with its reader, as <paramref name="client"/> is told.</summary>
        private static async Task<IEnumerable<(string Id, string? Problem)>> ReadProblemsAsync(HttpClient client)
        {
            PluginList? list = await client.GetFromJsonAsync<PluginList>("/api/plugins");
            return list!.Plugins.Select(plugin => (plugin.Id, plugin.ReaderProblem));
        }

        /// <summary>The words each plugin's reader found, as "plugin: words".</summary>
        private static async Task<IReadOnlyList<string>> ReadWordsAsync(ServerTestHost host, string path)
        {
            FileMetadata? metadata = await host.AdminClient.GetFromJsonAsync<FileMetadata>($"/api/shelves/docs/files/metadata?path={path}");
            return metadata!.Plugins.SelectMany(plugin => plugin.Value.Fields.Select(field => $"{plugin.Key}: {field.Value.Text}")).ToList();
        }

        private static Task<int> ReadReaderVersionAsync(ServerTestHost host, string sha256)
        {
            return host.Services.InTransactionAsync((_, session) => session.Connection.QuerySingleAsync<int>(
                "SELECT reader_version FROM content_plugin_metadata WHERE sha256 = @sha256", new { sha256 }, transaction: session.Transaction));
        }
    }
}
