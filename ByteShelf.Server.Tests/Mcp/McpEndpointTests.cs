using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using ByteShelf.Tools;
using ByteShelf.Tools.Mcp;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelf.Server.Version.Services;
using ByteShelfCommon;
using EasyReasy.Database;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace ByteShelf.Server.Tests.Mcp
{
    /// <summary>The server's /mcp: the CLI's tools, over Streamable HTTP, for a shelf key.</summary>
    public sealed class McpEndpointTests : IAsyncLifetime
    {
        private static readonly string[] ReadTools =
        {
            "download_deleted", "download_file", "find_duplicates", "get_info", "list_directory", "list_links", "list_shelves", "list_trash", "list_tree", "revoke_link", "search_files", "share", "shelf_info",
        };

        /// <summary>Tools reading is enough for that still change the shelf, which a replica therefore never offers.</summary>
        private static readonly string[] ReactingTools = { "react" };

        private static readonly string[] AddTools = { "create_directory", "create_upload_link", "upload_file" };

        private static readonly string[] WriteTools = { "delete", "empty_trash", "move", "restore", "set_description" };

        private ServerTestHost _host = null!;

        public async Task InitializeAsync()
        {
            _host = await ServerTestHost.StartAsync(services => new TestMetadataPlugins(TestMetadataPlugins.Declaration).AddTo(services));
            (await _host.AdminClient.PostAsJsonAsync("/api/shelves", new CreateShelfRequest { Name = "docs" })).EnsureSuccessStatusCode();
            (await _host.AdminClient.PostAsJsonAsync("/api/shelves", new CreateShelfRequest { Name = "other" })).EnsureSuccessStatusCode();
        }

        public async Task DisposeAsync()
        {
            await _host.DisposeAsync();
        }

        [Theory]
        [InlineData(ShelfPermission.Read)]
        [InlineData(ShelfPermission.AddOnly)]
        [InlineData(ShelfPermission.ReadWrite)]
        public async Task ListTools_ForAKey_OffersWhatItsPermissionAllowsAndNeverAdminOrLocalFileTools(ShelfPermission permission)
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", permission));

            IList<McpClientTool> tools = await client.ListToolsAsync();

            IEnumerable<string> expected = permission switch
            {
                ShelfPermission.Read => ReadTools.Concat(ReactingTools),
                ShelfPermission.AddOnly => ReadTools.Concat(ReactingTools).Concat(AddTools),
                _ => ReadTools.Concat(ReactingTools).Concat(AddTools).Concat(WriteTools),
            };
            Assert.Equal(expected.Order(StringComparer.Ordinal), tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        }

        [Fact]
        public async Task Connect_Instructions_NameTheKeysShelfAndAccess()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.AddOnly));

            Assert.Contains("one shelf, \"docs\", which every tool works on when you leave shelf out", Regex.Replace(client.ServerInstructions!, @"\s+", " "), StringComparison.Ordinal);
            Assert.Contains("The key's access is add-only", client.ServerInstructions, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Connect_Instructions_NameTheServersRelease()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read));

            string release = typeof(VersionService).Assembly.GetName().Version!.ToString(3);
            Assert.Contains($"This server is the ByteShelf server itself, release {release}, reached with a shelf key.", client.ServerInstructions, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ListTools_KeyReadingOneShelfAndAddingToAnother_OffersWhatEitherAllows()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyOnBothAsync(ShelfPermission.Read, ShelfPermission.AddOnly));

            IList<McpClientTool> tools = await client.ListToolsAsync();

            Assert.Equal(ReadTools.Concat(ReactingTools).Concat(AddTools).Order(StringComparer.Ordinal), tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        }

        [Fact]
        public async Task Connect_KeyOnTwoShelves_InstructionsNameEachWithItsAccessAndStoreOnlyWhereItMay()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyOnBothAsync(ShelfPermission.Read, ShelfPermission.AddOnly));
            string instructions = client.ServerInstructions!;

            Assert.Contains("give every tool the shelf to work on", instructions, StringComparison.Ordinal);
            Assert.Contains("- \"docs\": read", instructions, StringComparison.Ordinal);
            Assert.Contains("- \"other\": add-only", instructions, StringComparison.Ordinal);
            Assert.DoesNotContain("when you leave shelf out", Regex.Replace(instructions, @"\s+", " "), StringComparison.Ordinal);
            Assert.Contains("-T ./q3.pdf \"http://localhost/api/shelves/other/content", instructions, StringComparison.Ordinal);
            Assert.DoesNotContain("-T ./q3.pdf \"http://localhost/api/shelves/docs/content", instructions, StringComparison.Ordinal);
            Assert.Contains("never over a file already there", instructions, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Connect_KeyReadingTwoShelves_InstructionsShowNoStoring()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyOnBothAsync(ShelfPermission.Read, ShelfPermission.Read));

            Assert.DoesNotContain("-T ./q3.pdf", client.ServerInstructions, StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallTool_KeyOnTwoShelves_IsRefusedOnTheShelfThatDoesNotAllowIt()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyOnBothAsync(ShelfPermission.Read, ShelfPermission.AddOnly));

            CallToolResult onOther = await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["shelf"] = "other", ["path"] = "/a.txt", ["text"] = "hello" });
            CallToolResult onDocs = await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["shelf"] = "docs", ["path"] = "/a.txt", ["text"] = "hello" });

            AssertSucceeded(onOther);
            Assert.Equal(true, onDocs.IsError);
            Assert.Contains("(permission_denied)", TextOf(onDocs), StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallTool_ListShelvesWithAKeyOnTwoShelves_ListsExactlyThose()
        {
            await _host.CreateShelfAsync("hidden");
            await using McpClient client = await ConnectAsync(await CreateKeyOnBothAsync(ShelfPermission.Read, ShelfPermission.AddOnly));

            CallToolResult listed = await client.CallToolAsync("list_shelves", new Dictionary<string, object?>());

            AssertSucceeded(listed);
            Assert.Equal(new[] { "docs", "other" }, TextOf(listed).Split(Environment.NewLine).Select(line => line.Split("  ")[0]));
        }

        [Fact]
        public async Task Connect_Instructions_NameEveryToolOffered()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite));

            IList<McpClientTool> tools = await client.ListToolsAsync();

            Assert.All(tools, tool => Assert.Matches($@"(?<!\w){Regex.Escape(tool.Name)}(?!\w)", client.ServerInstructions));
        }

        [Fact]
        public async Task ListTools_OnAReplica_OffersOnlyTheReadingToolsThatChangeNothingAndSaysWhy()
        {
            string secret = await CreateKeyAsync("docs", ShelfPermission.ReadWrite);
            await TestReplicas.MarkAsReplicaAsync(_host.Services);

            await using McpClient client = await ConnectAsync(secret);

            Assert.Equal(ReadTools.Order(StringComparer.Ordinal), (await client.ListToolsAsync()).Select(tool => tool.Name).Order(StringComparer.Ordinal));
            Assert.Contains("This server is a replica, a read-only copy of another", client.ServerInstructions, StringComparison.Ordinal);
            Assert.DoesNotContain("The key's access is", client.ServerInstructions, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task CallTools_WithTheKeyAsBearerOrHeader_ActOnTheKeysShelf(bool asBearer)
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite), asBearer);

            CallToolResult stored = await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["shelf"] = "docs", ["path"] = "/notes/a.txt", ["text"] = "hello" });
            CallToolResult read = await client.CallToolAsync("download_file", new Dictionary<string, object?> { ["shelf"] = "docs", ["path"] = "/notes/a.txt" });

            AssertSucceeded(stored);
            Assert.Equal("hello", TextOf(read));
            Assert.Equal("hello", await _host.AdminClient.GetStringAsync("/api/shelves/docs/content?path=/notes/a.txt"));
        }

        [Fact]
        public async Task GetInfoAndSearchFiles_ReadPdf_ShowAndFindWhatItsContentsSay()
        {
            await StoreAsync("/q3.pdf", TestMedia.Pdf(pages: 3, title: "Q3 report"), "application/pdf");
            await _host.Services.ReadMetadataAsync();

            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read), asBearer: true);
            string info = TextOf(await client.CallToolAsync("get_info", new Dictionary<string, object?> { ["path"] = "/q3.pdf" }));
            string found = TextOf(await client.CallToolAsync("search_files", new Dictionary<string, object?> { ["text"] = "q3 report", ["minPageCount"] = 3 }));

            Assert.Contains("pages        3", info, StringComparison.Ordinal);
            Assert.Contains("title        Q3 report", info, StringComparison.Ordinal);
            Assert.StartsWith("/q3.pdf", found, StringComparison.Ordinal);
        }

        [Fact]
        public async Task GetInfo_FieldsPluginsDeclare_AreShownUnderTheirPlugin()
        {
            ShelfFile file = await StoreAsync("/a.txt", "a"u8.ToArray(), "text/plain");
            await _host.Services.SetFileDocumentAsync(file.Id, "{\"caption\":\"An apple\",\"rating\":4.5,\"due\":\"2026-03-01T14:30:00Z\",\"done\":false,\"undeclared\":1}");
            await _host.Services.RecordContentDocumentAsync(file.Sha256, "{\"width\":10}");

            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read), asBearer: true);
            string info = TextOf(await client.CallToolAsync("get_info", new Dictionary<string, object?> { ["path"] = "/a.txt" }));

            Assert.EndsWith(
                string.Join(
                    Environment.NewLine,
                    "Test plugin (test-plugin)",
                    "  Caption (caption): An apple",
                    "  Rating (rating): 4.5",
                    "  Due (due): 2026-03-01 14:30 UTC",
                    "  Done (done): no",
                    "  Width (width): 10"),
                info,
                StringComparison.Ordinal);
        }

        [Fact]
        public async Task GetInfo_TextOfAPluginAsLongAsMayBe_IsWhole()
        {
            ShelfFile file = await StoreAsync("/a.txt", "a"u8.ToArray(), "text/plain");
            string note = new string('x', 1000);
            await _host.Services.SetFileDocumentAsync(file.Id, $"{{\"note\":\"{note}\"}}");

            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read), asBearer: true);
            string info = TextOf(await client.CallToolAsync("get_info", new Dictionary<string, object?> { ["path"] = "/a.txt" }));

            Assert.EndsWith($"  Note (note): {note}", info, StringComparison.Ordinal);
        }

        [Fact]
        public async Task GetInfo_LongTextOfAPlugin_IsCut()
        {
            ShelfFile file = await StoreAsync("/a.txt", "a"u8.ToArray(), "text/plain");
            string note = string.Concat(Enumerable.Repeat("x", 999)) + "🎈 and more";
            await _host.Services.SetFileDocumentAsync(file.Id, $"{{\"note\":\"{note}\"}}");

            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read), asBearer: true);
            string info = TextOf(await client.CallToolAsync("get_info", new Dictionary<string, object?> { ["path"] = "/a.txt" }));

            Assert.EndsWith($"  Note (note): {new string('x', 999)}… ({note.Length} characters in all)", info, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("search_files")]
        [InlineData("find_duplicates")]
        public async Task SearchTool_FiltersOnPluginsFields_AreAllAskedOfTheServer(string tool)
        {
            ShelfFile first = await StoreAsync("/a/a.txt", "same"u8.ToArray(), "text/plain");
            ShelfFile second = await StoreAsync("/a/b.txt", "same"u8.ToArray(), "text/plain");
            ShelfFile third = await StoreAsync("/a/c.txt", "same"u8.ToArray(), "text/plain");
            await _host.Services.SetFileDocumentAsync(first.Id, "{\"rating\":4,\"done\":true}");
            await _host.Services.SetFileDocumentAsync(second.Id, "{\"rating\":5,\"done\":true}");
            await _host.Services.SetFileDocumentAsync(third.Id, "{\"rating\":5}");

            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read), asBearer: true);
            string found = TextOf(await client.CallToolAsync(tool, new Dictionary<string, object?> { ["pluginFields"] = new[] { "test-plugin.rating=4..5", "test-plugin.done=true" } }));

            Assert.Equal(["/a/a.txt", "/a/b.txt"], PathsIn(found));
        }

        [Theory]
        [InlineData("search_files")]
        [InlineData("find_duplicates")]
        public async Task SearchTool_FilterThatCannotBeRead_IsRefusedSayingSo(string tool)
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read), asBearer: true);

            CallToolResult refused = await client.CallToolAsync(tool, new Dictionary<string, object?> { ["pluginFields"] = new[] { "rating" } });

            Assert.True(refused.IsError);
            Assert.Contains("'rating' is not a filter on a plugin's field", TextOf(refused), StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("search_files")]
        [InlineData("find_duplicates")]
        public async Task SearchTool_EveryMetadataCriterion_IsAskedOfTheServer(string tool)
        {
            // The matching file, then one per criterion that fails only that one, each stored twice so
            // find_duplicates groups it. Built once each: two builds of a PDF differ in their bytes.
            DateTimeOffset taken = new DateTimeOffset(2024, 6, 1, 9, 0, 0, TimeSpan.Zero);
            const string Gps = "+59.3293+018.0686/";
            Dictionary<string, byte[]> files = new Dictionary<string, byte[]>
            {
                ["trip.mov"] = TestMedia.Movie(taken, TimeSpan.FromSeconds(90), location: Gps),
                ["indoors.mov"] = TestMedia.Movie(taken, TimeSpan.FromSeconds(90)),
                ["early.mov"] = TestMedia.Movie(new DateTimeOffset(2024, 5, 31, 23, 0, 0, TimeSpan.Zero), TimeSpan.FromSeconds(90), location: Gps),
                ["late.mov"] = TestMedia.Movie(new DateTimeOffset(2024, 6, 2, 0, 0, 0, TimeSpan.Zero), TimeSpan.FromSeconds(90), location: Gps),
                ["short.mov"] = TestMedia.Movie(taken, TimeSpan.FromSeconds(30), location: Gps),
                ["long.mov"] = TestMedia.Movie(taken, TimeSpan.FromSeconds(150), location: Gps),
                ["q3.pdf"] = TestMedia.Pdf(pages: 3, title: "Q3 report"),
                ["memo.pdf"] = TestMedia.Pdf(pages: 1, title: "Memo"),
                ["thesis.pdf"] = TestMedia.Pdf(pages: 4, title: "Thesis"),
            };
            foreach (string copy in new[] { "a", "b" })
            {
                foreach ((string name, byte[] content) in files)
                {
                    await StoreAsync($"/{copy}/{name}", content, name.EndsWith(".pdf", StringComparison.Ordinal) ? "application/pdf" : "video/quicktime");
                }
            }

            await _host.Services.ReadMetadataAsync();
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read), asBearer: true);

            string videos = TextOf(await client.CallToolAsync(tool, new Dictionary<string, object?>
            {
                ["takenFrom"] = "2024-06-01T00:00:00Z",
                ["takenBefore"] = "2024-06-02T00:00:00Z",
                ["hasGps"] = true,
                ["minDurationSeconds"] = 60,
                ["maxDurationSeconds"] = 120,
            }));
            string documents = TextOf(await client.CallToolAsync(tool, new Dictionary<string, object?> { ["minPageCount"] = 2, ["maxPageCount"] = 3 }));

            Assert.Equal(["/a/trip.mov", "/b/trip.mov"], PathsIn(videos));
            Assert.Equal(["/a/q3.pdf", "/b/q3.pdf"], PathsIn(documents));
        }

        [Fact]
        public async Task CallTools_ShelfLeftOut_ActOnTheKeysShelf()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite));

            AssertSucceeded(await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["path"] = "/a.txt", ["text"] = "keys shelf" }));
            CallToolResult read = await client.CallToolAsync("download_file", new Dictionary<string, object?> { ["path"] = "/a.txt" });

            Assert.Equal("keys shelf", TextOf(read));
            Assert.Equal("keys shelf", await _host.AdminClient.GetStringAsync("/api/shelves/docs/content?path=/a.txt"));
        }

        /// <summary>No link reaches the trash, so a deleted file not answered here points to the CLI's get-deleted.</summary>
        [Fact]
        public async Task CallTool_DownloadDeletedBinaryFile_PointsToGetDeleted()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite));
            AssertSucceeded(await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["path"] = "/a.bin", ["base64"] = Convert.ToBase64String(new byte[] { 0xff, 0xfe, 0x00 }) }));
            TrashEntry deleted = (await (await _host.AdminClient.DeleteAsync("/api/shelves/docs/files?path=/a.bin")).Content.ReadFromJsonAsync<TrashEntry>())!;

            CallToolResult read = await client.CallToolAsync("download_deleted", new Dictionary<string, object?> { ["deletionId"] = deleted.DeletionId });

            Assert.True(read.IsError);
            Assert.Contains($"byteshelf get-deleted docs {deleted.DeletionId:D}", TextOf(read), StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallTool_DownloadABinaryFile_PointsToShareFile()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite));
            AssertSucceeded(await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["path"] = "/a.bin", ["base64"] = Convert.ToBase64String(new byte[] { 0xff, 0xfe, 0x00 }) }));

            CallToolResult read = await client.CallToolAsync("download_file", new Dictionary<string, object?> { ["path"] = "/a.bin" });

            Assert.Equal(true, read.IsError);
            Assert.Contains("make a link to it with share", TextOf(read), StringComparison.Ordinal);
            Assert.DoesNotContain("local file", TextOf(read), StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallTool_DownloadAnImage_AnswersItAsAnImage()
        {
            byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0xFF };
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite));
            AssertSucceeded(await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["path"] = "/a.png", ["base64"] = Convert.ToBase64String(png) }));

            CallToolResult read = await client.CallToolAsync("download_file", new Dictionary<string, object?> { ["path"] = "/a.png" });

            AssertSucceeded(read);
            ImageContentBlock image = Assert.Single(read.Content.OfType<ImageContentBlock>());
            Assert.Equal("image/png", image.MimeType);
            Assert.Equal(png, image.DecodedData.ToArray());
        }

        [Fact]
        public async Task CallTool_DownloadTextStoredAsAnImage_AnswersTheText()
        {
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"/>";
            await StoreAsync("/logo.svg", Encoding.UTF8.GetBytes(svg), "image/svg+xml");
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read));

            CallToolResult read = await client.CallToolAsync("download_file", new Dictionary<string, object?> { ["path"] = "/logo.svg" });

            AssertSucceeded(read);
            Assert.Empty(read.Content.OfType<ImageContentBlock>());
            Assert.Equal(svg, TextOf(read));
        }

        [Fact]
        public async Task CallTool_DownloadAnImageOfAKindModelsCannotTakeWithoutAPlugin_SaysWhyAndHowToFetchIt()
        {
            await StoreAsync("/a.heic", [0xff, 0xfe, 0x00], "image/heic");
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read));

            CallToolResult read = await client.CallToolAsync("download_file", new Dictionary<string, object?> { ["path"] = "/a.heic" });

            Assert.Equal(true, read.IsError);
            Assert.EndsWith(
                "/a.heic is neither UTF-8 text nor a PNG, JPEG, GIF or WebP image, and this server has no plugin that makes a preview of image/heic; "
                + "make a link to it with share and fetch it from there, such as with curl.",
                TextOf(read),
                StringComparison.Ordinal);
        }

        [Fact]
        public async Task Connect_WithoutAPluginThatMakesPreviews_SaysThereAreNone()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read));

            McpClientTool download = (await client.ListToolsAsync()).Single(tool => tool.Name == "download_file");

            Assert.EndsWith("This server has no plugin that makes previews for agents, so any other file, an image too, comes only with why and where to get it.", download.Description, StringComparison.Ordinal);
            Assert.Contains("This server has no plugin that makes previews for agents, so any other file, an image too, comes only with why", Regex.Replace(client.ServerInstructions!, @"\s+", " "), StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallTool_MissingARequiredArgument_NamesIt()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite));

            CallToolResult shared = await client.CallToolAsync("share", new Dictionary<string, object?> { ["expiresIn"] = "1h" });

            Assert.Equal(true, shared.IsError);
            Assert.Equal("share needs path.", TextOf(shared));
        }

        [Fact]
        public async Task CallTool_MoveAndSetDescriptionWithLists_ApplyEachItem()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite));
            AssertSucceeded(await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["path"] = "/a.txt", ["text"] = "a" }));
            AssertSucceeded(await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["path"] = "/b.txt", ["text"] = "b" }));

            CallToolResult moved = await client.CallToolAsync("move", new Dictionary<string, object?>
            {
                ["moves"] = new[] { new Dictionary<string, string> { ["path"] = "/a.txt", ["toPath"] = "/archive/a.txt" } },
            });
            CallToolResult intoDirectory = await client.CallToolAsync("move", new Dictionary<string, object?> { ["paths"] = new[] { "/b.txt" }, ["intoDirectory"] = "/archive" });
            CallToolResult described = await client.CallToolAsync("set_description", new Dictionary<string, object?>
            {
                ["descriptions"] = new[] { new Dictionary<string, string> { ["path"] = "/archive/a.txt", ["description"] = "Signed" } },
            });

            Assert.Equal("Moved /a.txt to /archive/a.txt", TextOf(moved));
            Assert.Equal("Moved /b.txt to /archive/b.txt", TextOf(intoDirectory));
            Assert.Equal("Described /archive/a.txt", TextOf(described));
        }

        [Fact]
        public async Task CallTool_ReactWithAReadKey_GivesTheKeysReactionOrSaysWhyNot()
        {
            await StoreAsync("/a.txt", Encoding.UTF8.GetBytes("a"), "text/plain");
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read));

            CallToolResult given = await client.CallToolAsync("react", new Dictionary<string, object?> { ["paths"] = new[] { "/a.txt", "/missing.txt" }, ["reaction"] = "toLookAt" });

            string[] givenLines = TextOf(given).Split(Environment.NewLine);
            Assert.Equal("Gave 👀 toLookAt to /a.txt  👀 1 (yours)", givenLines[0]);
            Assert.StartsWith("Did not react to /missing.txt: ", givenLines[1], StringComparison.Ordinal);
            Assert.EndsWith("(not_found)", givenLines[1], StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallTool_ReactTakingBackWithAReadKey_TakesTheKeysReactionBack()
        {
            await StoreAsync("/a.txt", Encoding.UTF8.GetBytes("a"), "text/plain");
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read));
            await client.CallToolAsync("react", new Dictionary<string, object?> { ["paths"] = new[] { "/a.txt" }, ["reaction"] = "toLookAt" });

            CallToolResult takenBack = await client.CallToolAsync("react", new Dictionary<string, object?> { ["paths"] = new[] { "/a.txt" }, ["reaction"] = "toLookAt", ["takeBack"] = true });

            Assert.Equal("Took back 👀 toLookAt from /a.txt", TextOf(takenBack));
            Assert.Empty((await _host.AdminClient.GetFromJsonAsync<IReadOnlyList<GivenReaction>>("/api/shelves/docs/files/reactions?path=/a.txt"))!);
        }

        [Fact]
        public async Task CallTool_ReactWithAKindThereIsNot_SaysWhichThereAre()
        {
            await StoreAsync("/a.txt", Encoding.UTF8.GetBytes("a"), "text/plain");
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read));

            CallToolResult result = await client.CallToolAsync("react", new Dictionary<string, object?> { ["paths"] = new[] { "/a.txt" }, ["reaction"] = "meh" });

            Assert.Equal(true, result.IsError);
            Assert.Contains($"'meh' is none of the reactions: {TextFormat.ReactionKinds}.", TextOf(result), StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallTool_UploadBase64_StoresTheBytes()
        {
            byte[] bytes = { 0x89, 0x50, 0x4E, 0x47, 0x00, 0xFF, 0xFE, 0x0A };
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.AddOnly));

            CallToolResult stored = await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["shelf"] = "docs", ["path"] = "/pics/a.png", ["base64"] = Convert.ToBase64String(bytes) });

            AssertSucceeded(stored);
            Assert.Equal(bytes, await _host.AdminClient.GetByteArrayAsync("/api/shelves/docs/content?path=/pics/a.png"));
        }

        [Fact]
        public async Task CallTool_UploadBase64OverTheCap_IsRefusedAndStoresNothing()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.AddOnly));

            CallToolResult result = await client.CallToolAsync(
                "upload_file", new Dictionary<string, object?> { ["shelf"] = "docs", ["path"] = "/big.bin", ["base64"] = Convert.ToBase64String(new byte[ByteShelfMcpTools.MaxInlineBytes + 1]) });

            Assert.Equal(true, result.IsError);
            Assert.Contains($"more than the {TextFormat.Size(ByteShelfMcpTools.MaxInlineBytes)}", TextOf(result), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.NotFound, (await _host.AdminClient.GetAsync("/api/shelves/docs/content?path=/big.bin")).StatusCode);
        }

        [Fact]
        public async Task CallTool_ShareWithoutAPublicUrl_AnswersALinkOnTheAddressTheAgentCalledThatServesTheFile()
        {
            // The tools reach the API at http://localhost/ (the test's self address), so a link put on
            // that one rather than on the address the agent called shows.
            Uri publicAddress = new Uri("http://shelf.example.test/");
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite), endpoint: new Uri(publicAddress, "mcp"));
            AssertSucceeded(await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["shelf"] = "docs", ["path"] = "/a.txt", ["text"] = "shared" }));

            CallToolResult shared = await client.CallToolAsync("share", new Dictionary<string, object?> { ["shelf"] = "docs", ["path"] = "/a.txt" });

            AssertSucceeded(shared);
            Uri link = new Uri(TextOf(shared).Split(Environment.NewLine)[0]);
            Assert.Equal(publicAddress.GetLeftPart(UriPartial.Authority), link.GetLeftPart(UriPartial.Authority));
            Assert.StartsWith("/s/", link.AbsolutePath, StringComparison.Ordinal);
            Assert.Equal("shared", await _host.AnonymousClient.GetStringAsync(link.PathAndQuery));
        }

        [Fact]
        public async Task CallTool_ReadKeySharesListsAndRevokesALink_LinkServesTheFileThenNoLonger()
        {
            (await _host.AdminClient.PutAsync("/api/shelves/docs/content?path=/a.txt", new StringContent("once"))).EnsureSuccessStatusCode();
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read));

            CallToolResult shared = await client.CallToolAsync("share", new Dictionary<string, object?> { ["path"] = "/a.txt", ["expiresIn"] = "5m" });
            string url = new Uri(TextOf(shared).Split(Environment.NewLine)[0]).PathAndQuery;
            string linkId = Regex.Match(TextOf(shared), "its id is ([0-9a-f-]{36})").Groups[1].Value;
            string read = await _host.AnonymousClient.GetStringAsync(url);
            string listed = TextOf(await client.CallToolAsync("list_links", new Dictionary<string, object?>()));
            CallToolResult revoked = await client.CallToolAsync("revoke_link", new Dictionary<string, object?> { ["linkId"] = linkId });

            Assert.Equal("once", read);
            Assert.StartsWith($"{linkId}  shares /a.txt as the file  by ", listed, StringComparison.Ordinal);
            AssertSucceeded(revoked);
            Assert.Equal(HttpStatusCode.NotFound, (await _host.AnonymousClient.GetAsync(url)).StatusCode);
        }

        [Fact]
        public async Task CallTool_CreateUploadLinkWithAnAddOnlyKey_AnswersALinkThatStoresTheFileWithoutTheKey()
        {
            Uri publicAddress = new Uri("http://shelf.example.test/");
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.AddOnly), endpoint: new Uri(publicAddress, "mcp"));

            CallToolResult created = await client.CallToolAsync(
                "create_upload_link", new Dictionary<string, object?> { ["path"] = "/in/q3.pdf", ["description"] = "Q3 report" });

            AssertSucceeded(created);
            Uri link = new Uri(TextOf(created).Split(Environment.NewLine)[0]);
            Assert.Equal(publicAddress.GetLeftPart(UriPartial.Authority), link.GetLeftPart(UriPartial.Authority));
            (await _host.AnonymousClient.PutAsync(link.PathAndQuery, new ByteArrayContent(new byte[] { 1, 2, 3 }))).EnsureSuccessStatusCode();
            ShelfFile stored = (await _host.AdminClient.GetFromJsonAsync<ShelfFile>("/api/shelves/docs/files?path=/in/q3.pdf"))!;
            Assert.Equal((3L, "application/pdf", "Q3 report"), (stored.SizeBytes, stored.ContentType, stored.Description));
        }

        [Theory]
        [InlineData(ShelfPermission.Read, false, null)]
        [InlineData(ShelfPermission.AddOnly, true, "never over a file already there")]
        [InlineData(ShelfPermission.ReadWrite, true, "add &overwrite=true to replace a file")]
        public async Task Instructions_GiveCurlCommandsForWhatTheKeyMayDoOnTheAddressTheAgentCalled(ShelfPermission permission, bool stores, string? overwriting)
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", permission), endpoint: new Uri("http://shelf.example.test/mcp"));
            string instructions = client.ServerInstructions!;
            string content = "\"http://shelf.example.test/api/shelves/docs/content?path=/reports/q3.pdf\"";

            Assert.Contains($"-o q3.pdf {content}", instructions, StringComparison.Ordinal);
            Assert.Equal(stores, instructions.Contains($"-T ./q3.pdf {content}", StringComparison.Ordinal));
            Assert.Equal(stores, instructions.Contains("give upload_file the contents", StringComparison.Ordinal));
            Assert.Equal(permission == ShelfPermission.ReadWrite, instructions.Contains("&overwrite=true", StringComparison.Ordinal));
            if (overwriting != null)
            {
                Assert.Contains(overwriting, instructions, StringComparison.Ordinal);
            }
        }

        [Fact]
        public async Task Instructions_WithAPublicUrl_GiveCurlCommandsOnIt()
        {
            await using ServerTestHost host = await ServerTestHost.StartAsync(services => services.AddSingleton(new PublicAddress("https://files.example.com/shelf")));
            await host.CreateShelfAsync("docs");
            string secret = (await host.CreateKeyAsync("docs", ShelfPermission.Read)).Secret;

            await using McpClient client = await ConnectAsync(secret, endpoint: new Uri("http://shelf.example.test/mcp"), host: host);

            Assert.Contains("-o q3.pdf \"https://files.example.com/shelf/api/shelves/docs/content?path=/reports/q3.pdf\"", client.ServerInstructions, StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallTool_AnotherShelf_IsNotFound()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite));

            CallToolResult result = await client.CallToolAsync("list_directory", new Dictionary<string, object?> { ["shelf"] = "other" });

            Assert.Equal(true, result.IsError);
            Assert.EndsWith($"({ErrorCodes.NotFound})", TextOf(result), StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallTool_AddOnlyKeyOverwriting_IsRefusedByTheApi()
        {
            await StoreAsync("/a.txt", Encoding.UTF8.GetBytes("kept"), "text/plain");
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.AddOnly));

            CallToolResult result = await client.CallToolAsync(
                "upload_file", new Dictionary<string, object?> { ["shelf"] = "docs", ["path"] = "/a.txt", ["text"] = "wiped", ["overwrite"] = true });

            Assert.Equal(true, result.IsError);
            Assert.EndsWith($"({ErrorCodes.PermissionDenied})", TextOf(result), StringComparison.Ordinal);
            Assert.Equal("kept", await _host.AdminClient.GetStringAsync("/api/shelves/docs/content?path=/a.txt"));
        }

        [Fact]
        public async Task CallTool_WithALocalPath_SaysTheServerCannotReachTheAgentsFiles()
        {
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.ReadWrite));

            CallToolResult result = await client.CallToolAsync("upload_file", new Dictionary<string, object?> { ["shelf"] = "docs", ["path"] = "/a.txt", ["localPath"] = "/etc/hostname" });

            Assert.Equal(true, result.IsError);
            Assert.Contains("cannot reach your files", TextOf(result), StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallTool_NotOfferedToTheKey_IsAnUnknownToolAndChangesNothing()
        {
            await StoreAsync("/a.txt", Encoding.UTF8.GetBytes("kept"), "text/plain");
            (await _host.AdminClient.DeleteAsync("/api/shelves/docs/files?path=/a.txt")).EnsureSuccessStatusCode();
            await using McpClient client = await ConnectAsync(await CreateKeyAsync("docs", ShelfPermission.Read));

            McpProtocolException exception = await Assert.ThrowsAsync<McpProtocolException>(
                () => client.CallToolAsync("empty_trash", new Dictionary<string, object?> { ["shelf"] = "docs" }).AsTask());

            Assert.Contains("empty_trash", exception.Message, StringComparison.Ordinal);
            Assert.Single((await _host.AdminClient.GetFromJsonAsync<List<TrashEntry>>("/api/shelves/docs/trash"))!);
        }

        [Fact]
        public async Task Post_WithoutAKey_Returns401()
        {
            HttpResponseMessage response = await _host.AnonymousClient.PostAsync("/mcp", JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }));

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Post_WithAUsersSession_Returns401()
        {
            HttpResponseMessage response = await _host.AdminClient.PostAsync("/mcp", JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }));

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Post_WithAKeyThatIsNotOne_Returns401()
        {
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ShelfKeys.SecretPrefix + "not-a-key");

            HttpResponseMessage response = await _host.AnonymousClient.SendAsync(request);

            // invalid_token, as for any bearer token refused (RFC 6750), with where the resource's metadata is.
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            string challenge = Assert.Single(response.Headers.WwwAuthenticate).ToString();
            Assert.Contains("error=\"invalid_token\"", challenge, StringComparison.Ordinal);
            Assert.Contains("resource_metadata=", challenge, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Post_WithAKeyThatReachesNoShelf_Returns403()
        {
            CreatedShelfKey created = await _host.CreateKeyAsync("docs", ShelfPermission.Read);
            // The grant alone goes, past ShelfKeyRemoval, as a replica holds a key whose grant is still to come.
            using (IServiceScope scope = _host.Services.CreateScope())
            await using (IDbTransactionSession session = await scope.ServiceProvider.GetRequiredService<IDbSessionFactory>().CreateSessionWithTransactionAsync())
            {
                IShelfKeyGrantRepository grants = scope.ServiceProvider.GetRequiredService<IShelfKeyGrantRepository>();
                Guid docsId = Assert.Single(await grants.GetForKeyAsync(created.Key.Id, session)).Grant.ShelfId;
                Assert.True(await grants.DeleteAsync(docsId, created.Key.Id, DateTimeOffset.UtcNow, session));
                await session.CommitAsync();
            }

            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", created.Secret);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Accept.ParseAdd("text/event-stream");

            HttpResponseMessage response = await _host.AnonymousClient.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(ErrorCodes.PermissionDenied, (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Code);
        }

        [Fact]
        public async Task LlmsTxt_WithoutSigningIn_DescribesTheServerAsText()
        {
            HttpResponseMessage response = await _host.AnonymousClient.GetAsync("/llms.txt");

            Assert.Equal(("text/plain", HttpStatusCode.OK), (response.Content.Headers.ContentType?.MediaType, response.StatusCode));
            Assert.StartsWith("# ByteShelf", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        /// <summary>Stores <paramref name="content"/> on the docs shelf as the admin, typed <paramref name="contentType"/>.</summary>
        /// <summary>The stored files' paths a tool's answer names, in order.</summary>
        private static List<string> PathsIn(string answer)
        {
            return Regex.Matches(answer, @"/[ab]/[\w.]+").Select(match => match.Value).Order(StringComparer.Ordinal).ToList();
        }

        private Task<ShelfFile> StoreAsync(string path, byte[] content, string contentType)
        {
            return _host.PutAsAdminAsync("docs", path, content, contentType);
        }

        private static string TextOf(CallToolResult result)
        {
            return string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        }

        private static void AssertSucceeded(CallToolResult result)
        {
            Assert.True(result.IsError != true, $"The tool failed: {TextOf(result)}");
        }

        private async Task<string> CreateKeyAsync(string shelf, ShelfPermission permission)
        {
            return (await _host.CreateKeyAsync(shelf, permission)).Secret;
        }

        /// <summary>A key made on "docs" with <paramref name="onDocs"/>, then given "other" with <paramref name="onOther"/>.</summary>
        private async Task<string> CreateKeyOnBothAsync(ShelfPermission onDocs, ShelfPermission onOther)
        {
            CreatedShelfKey created = await _host.CreateKeyAsync("docs", onDocs);
            (await _host.AdminClient.PutAsJsonAsync($"/api/keys/{created.Key.Id}/grants/other", new SetShelfKeyGrantRequest { Permission = onOther })).EnsureSuccessStatusCode();
            return created.Secret;
        }

        private Task<McpClient> ConnectAsync(string secret, bool asBearer = true, Uri? endpoint = null, ServerTestHost? host = null)
        {
            HttpClientTransportOptions options = new HttpClientTransportOptions
            {
                Endpoint = endpoint ?? new Uri("http://localhost/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = asBearer
                    ? new Dictionary<string, string> { ["Authorization"] = $"Bearer {secret}" }
                    : new Dictionary<string, string> { [ShelfKeys.HeaderName] = secret },
            };

            return McpClient.CreateAsync(new HttpClientTransport(options, (host ?? _host).CreateClient(), ownsHttpClient: true));
        }
    }
}
