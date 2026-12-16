using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ByteShelf.Cli.Commands;
using ByteShelf.Cli.Config;
using ByteShelf.Cli.Connection;
using ByteShelf.Tools;
using ByteShelf.Cli.Tests.TestUtilities;
using ByteShelfClient;
using ByteShelfCommon;
using ByteShelfCommon.Serialization;

namespace ByteShelf.Cli.Tests
{
    /// <summary>The commands over an in-memory client: what they send, print and answer.</summary>
    public sealed class CliAppTests : IAsyncLifetime, IDisposable
    {
        private const string AdaPassword = "a-long-password";

        private readonly InMemoryClientSource _clients = new InMemoryClientSource();
        private readonly WorkFolder _work = new WorkFolder();

        /// <summary>
        /// The CLI's release as its assembly version says, which carries the csproj's Version and never
        /// the commit, so it does not ask the code under test.
        /// </summary>
        private static string CliRelease => typeof(CliApp).Assembly.GetName().Version!.ToString(3);

        private IShelfClient Docs => _clients.Client.Shelf("docs");

        public async Task InitializeAsync()
        {
            await _clients.Client.CreateShelfAsync("docs");
        }

        public Task DisposeAsync()
        {
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            _work.Dispose();
        }

        [Fact]
        public async Task Put_ToAPathEndingInASlash_KeepsTheFileNameAndTypesItByExtension()
        {
            await File.WriteAllTextAsync(_work.File("receipt.pdf"), "%PDF");

            CliRun run = await RunAsync("put", _work.File("receipt.pdf"), "docs:/2026/");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            ShelfFile stored = await Docs.GetFileAsync("/2026/receipt.pdf");
            Assert.Equal(("application/pdf", 4L), (stored.ContentType, stored.SizeBytes));
        }

        [Fact]
        public async Task Put_WithAType_StoresThatType()
        {
            await File.WriteAllTextAsync(_work.File("data.bin"), "{}");

            await RunAsync("put", _work.File("data.bin"), "docs:/data.bin", "--type", "application/json");

            Assert.Equal("application/json", (await Docs.GetFileAsync("/data.bin")).ContentType);
        }

        [Fact]
        public async Task Put_OverwritingATakenPath_ReplacesTheFile()
        {
            await UploadAsync("/a.txt", "old");
            await File.WriteAllTextAsync(_work.File("a.txt"), "new");

            CliRun refused = await RunAsync("put", _work.File("a.txt"), "docs:/a.txt");
            CliRun replaced = await RunAsync("put", _work.File("a.txt"), "docs:/a.txt", "--overwrite");

            Assert.Equal((CliApp.Failed, CliApp.Succeeded), (refused.ExitCode, replaced.ExitCode));
            Assert.Equal("new", await ReadAsync("/a.txt"));
        }

        [Fact]
        public async Task Put_LocalFileMissing_FailsAsMisuse()
        {
            CliRun run = await RunAsync("put", _work.File("missing.txt"), "docs:/");

            Assert.Equal(CliApp.Misused, run.ExitCode);
            Assert.StartsWith("There is no file", run.Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Put_FromStandardInput_StoresWhatWasPiped()
        {
            CliRun run = await RunAsync(new[] { "put", "-", "docs:/notes.txt" }, input: "piped text");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal("piped text", await ReadAsync("/notes.txt"));
        }

        [Fact]
        public async Task Put_FromStandardInputToADirectory_IsRefused()
        {
            CliRun run = await RunAsync(new[] { "put", "-", "docs:/notes/" }, input: "text");

            Assert.Equal((CliApp.Misused, "Standard input has no file name; end the path with one."), (run.ExitCode, run.Error));
            Assert.Empty((await Docs.ListAsync()).Files);
        }

        [Fact]
        public async Task Get_ToAFileThatExists_IsRefusedAndKeepsIt()
        {
            await UploadAsync("/a.txt", "from the shelf");
            await File.WriteAllTextAsync(_work.File("a.txt"), "local");

            CliRun run = await RunAsync("get", "docs:/a.txt", _work.File("a.txt"));

            Assert.Equal((CliApp.Misused, $"{_work.File("a.txt")} exists already; ask to overwrite it."), (run.ExitCode, run.Error));
            Assert.Equal("local", await File.ReadAllTextAsync(_work.File("a.txt")));
        }

        [Fact]
        public async Task Get_Overwriting_ReplacesTheLocalFileAndLeavesNothingElse()
        {
            await UploadAsync("/a.txt", "from the shelf");
            await File.WriteAllTextAsync(_work.File("a.txt"), "local");

            CliRun run = await RunAsync("get", "docs:/a.txt", _work.File("a.txt"), "--overwrite");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal("from the shelf", await File.ReadAllTextAsync(_work.File("a.txt")));
            Assert.Equal(new[] { "a.txt" }, Directory.GetFiles(_work.Path).Select(Path.GetFileName));
        }

        [Fact]
        public async Task Get_IntoALocalDirectory_SavesUnderTheFileName()
        {
            await UploadAsync("/reports/q3.txt", "q3");

            CliRun run = await RunAsync("get", "docs:/reports/q3.txt", _work.Path);

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal("q3", await File.ReadAllTextAsync(_work.File("q3.txt")));
        }

        [Fact]
        public async Task Get_ToStandardOutput_WritesOnlyTheBytes()
        {
            await UploadAsync("/a.txt", "the bytes");

            CliRun run = await RunAsync("get", "docs:/a.txt", "-");

            Assert.Equal(("the bytes", string.Empty), (Encoding.UTF8.GetString(run.BinaryOutput), run.Output));
        }

        [Fact]
        public async Task Get_ADirectory_SavesItsTreeAsTheFolderWithEmptyOnes()
        {
            await UploadAsync("/reports/q3.txt", "q3");
            await UploadAsync("/reports/2026/q4.txt", "q4");
            await Docs.CreateDirectoryAsync("/reports/empty");
            await UploadAsync("/elsewhere.txt", "no");

            CliRun run = await RunAsync("get", "docs:/reports", _work.File("out"));

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.StartsWith($"Saved 2 files (4 B) to {_work.File("out")}.", run.Output, StringComparison.Ordinal);
            Assert.Equal(("q3", "q4"), (await File.ReadAllTextAsync(_work.File("out/q3.txt")), await File.ReadAllTextAsync(_work.File("out/2026/q4.txt"))));
            Assert.True(Directory.Exists(_work.File("out/empty")));
            Assert.Equal(2, Directory.GetFiles(_work.File("out"), "*", SearchOption.AllDirectories).Length);
        }

        [Fact]
        public async Task Get_TheShelfsRootIntoAFolderThatExists_SavesTheShelfUnderItsName()
        {
            await UploadAsync("/a/b.txt", "b");

            CliRun run = await RunAsync("get", "docs", _work.Path);

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal("b", await File.ReadAllTextAsync(_work.File("docs/a/b.txt")));
        }

        [Fact]
        public async Task Get_ADirectoryOverALocalFile_LeavesThatFileOutSavesTheRestAndFails()
        {
            await UploadAsync("/r/a.txt", "from the shelf");
            await UploadAsync("/r/b.txt", "b");
            Directory.CreateDirectory(_work.File("r"));
            await File.WriteAllTextAsync(_work.File("r/a.txt"), "local");

            // Into the folder that exists, so as r inside it: the same folder again.
            CliRun run = await RunAsync("get", "docs:/r", _work.Path);

            Assert.Equal(CliApp.Failed, run.ExitCode);
            Assert.Contains("/r/a.txt: ", run.Output, StringComparison.Ordinal);
            Assert.Equal(("local", "b"), (await File.ReadAllTextAsync(_work.File("r/a.txt")), await File.ReadAllTextAsync(_work.File("r/b.txt"))));
        }

        [Fact]
        public async Task DownloadAsync_DirectoryOfMoreThanOnePage_SavesEveryEntry()
        {
            await UploadAsync("/many/a/1.txt", "1");
            await UploadAsync("/many/2.txt", "2");
            await UploadAsync("/many/3.txt", "3");

            FolderTransferResult result = await FolderTransfers.DownloadAsync(Docs, ShelfLocation.Parse("docs:/many"), _work.File("out"), overwrite: false, EncryptedFiles.SavedAsTheyAre, CancellationToken.None, pageSize: 2);

            Assert.Equal((3, true), (result.Files, result.IsComplete));
            Assert.Equal(new[] { "1.txt", "2.txt", "3.txt" }, Directory.GetFiles(_work.File("out"), "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order());
        }

        // Not tested: get with no local target, which saves into the working folder. The tests run in
        // parallel in one process, so none may change the working folder; the default is the same
        // "the entry's own name" a single-file get has always used.

        [Fact]
        public async Task Get_ADirectoryOverwriting_ReplacesTheLocalFiles()
        {
            await UploadAsync("/r/a.txt", "from the shelf");
            Directory.CreateDirectory(_work.File("r"));
            await File.WriteAllTextAsync(_work.File("r/a.txt"), "local");

            CliRun run = await RunAsync("get", "docs:/r", _work.Path, "--overwrite");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal("from the shelf", await File.ReadAllTextAsync(_work.File("r/a.txt")));
        }

        [Fact]
        public async Task Get_ADirectoryWithALocalFolderWhereAFileGoes_LeavesThatFileOut()
        {
            await UploadAsync("/r/a.txt", "a");
            Directory.CreateDirectory(_work.File("r/a.txt"));

            CliRun run = await RunAsync("get", "docs:/r", _work.Path);

            Assert.Equal(CliApp.Failed, run.ExitCode);
            Assert.Contains("/r/a.txt: a local folder of that name is in the way.", run.Output, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Put_AFolderOverTheQuota_StopsAndSaysWhatItStoredFirst()
        {
            await _clients.Client.CreateShelfAsync("small", quotaBytes: 4);
            Directory.CreateDirectory(_work.File("photos"));
            await File.WriteAllTextAsync(_work.File("photos/a.txt"), "aaa");
            await File.WriteAllTextAsync(_work.File("photos/b.txt"), "bbb");
            await File.WriteAllTextAsync(_work.File("photos/c.txt"), "c");

            CliRun run = await RunAsync("put", _work.File("photos"), "small");

            Assert.Equal(CliApp.Failed, run.ExitCode);
            string[] lines = run.Output.TrimEnd().Split(Environment.NewLine);
            Assert.Equal("Uploaded 1 file (3 B) to small:/photos.", lines[0]);
            Assert.StartsWith("Stopped before the end: ", lines[1], StringComparison.Ordinal);
            Assert.Contains(ErrorCodes.QuotaExceeded, lines[1], StringComparison.Ordinal);
            Assert.Equal(new[] { "/photos/a.txt" }, (await _clients.Client.Shelf("small").ListAsync("/photos")).Files.Select(file => file.Path));
        }

        [Fact]
        public async Task Put_AFolderOverwriting_ReplacesTheFilesOnTheShelf()
        {
            await UploadAsync("/photos/a.txt", "on the shelf");
            Directory.CreateDirectory(_work.File("photos"));
            await File.WriteAllTextAsync(_work.File("photos/a.txt"), "local");

            CliRun run = await RunAsync("put", _work.File("photos"), "docs", "--overwrite");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal("local", await ReadAsync("/photos/a.txt"));
        }

        [Fact]
        public async Task Put_AFolderToAPathNotEndingInASlash_StoresItAsThatDirectory()
        {
            Directory.CreateDirectory(_work.File("photos"));
            await File.WriteAllTextAsync(_work.File("photos/a.txt"), "a");

            await RunAsync("put", _work.File("photos"), "docs:/2026/holiday");

            Assert.Equal("a", await ReadAsync("/2026/holiday/a.txt"));
        }

        [Fact]
        public async Task Put_AFolderThatIsASymbolicLink_FailsAsMisuseAndStoresNothing()
        {
            Directory.CreateDirectory(_work.File("real"));
            await File.WriteAllTextAsync(_work.File("real/a.txt"), "a");
            Directory.CreateSymbolicLink(_work.File("link"), _work.File("real"));

            CliRun run = await RunAsync("put", _work.File("link"), "docs");

            Assert.Equal(CliApp.Misused, run.ExitCode);
            Assert.Equal($"{_work.File("link")} is a symbolic link, which is never followed; give the folder it points at.", run.Error);
            Assert.Empty((await Docs.ListAsync()).Directories);
        }

        [Fact]
        public async Task Put_AFolderWithADescription_FailsAsMisuse()
        {
            Directory.CreateDirectory(_work.File("photos"));

            CliRun run = await RunAsync("put", _work.File("photos"), "docs:/", "--description", "Holiday");

            Assert.Equal((CliApp.Misused, "--type and --description are for one file, not a folder."), (run.ExitCode, run.Error));
            Assert.Empty((await Docs.ListAsync()).Directories);
        }

        [Fact]
        public async Task Tree_EmptyDirectory_SaysNothingIsUnderIt()
        {
            await Docs.CreateDirectoryAsync("/empty");

            CliRun run = await RunAsync("tree", "docs:/empty");

            Assert.Equal("Nothing under it.", run.Output.TrimEnd());
        }

        [Fact]
        public async Task Get_ADirectoryToStandardOutput_FailsAsMisuse()
        {
            await Docs.CreateDirectoryAsync("/r");

            CliRun run = await RunAsync("get", "docs:/r", "-");

            Assert.Equal((CliApp.Misused, "'docs:/r' is a directory; save it to a local folder, not to stdout."), (run.ExitCode, run.Error));
        }

        [Fact]
        public async Task Put_AFolder_StoresItsTreeWithEmptyFoldersUnderItsName()
        {
            Directory.CreateDirectory(_work.File("photos/sub"));
            Directory.CreateDirectory(_work.File("photos/empty"));
            await File.WriteAllTextAsync(_work.File("photos/a.jpg"), "a");
            await File.WriteAllTextAsync(_work.File("photos/sub/b.txt"), "bb");

            CliRun run = await RunAsync("put", _work.File("photos"), "docs:/2026/");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.StartsWith("Uploaded 2 files (3 B) to docs:/2026/photos.", run.Output, StringComparison.Ordinal);
            DirectoryTree tree = await Docs.ListTreeAsync(new TreeQuery { Under = "/2026/photos" });
            Assert.Equal(new[] { "/2026/photos/empty", "/2026/photos/sub" }, tree.Directories.Select(directory => directory.Path));
            Assert.Equal(new[] { ("/2026/photos/a.jpg", "image/jpeg"), ("/2026/photos/sub/b.txt", "text/plain") }, tree.Files.Select(file => (file.Path, file.ContentType)));
        }

        [Fact]
        public async Task Put_AFolderWithATakenPathAndALink_LeavesThemOutStoresTheRestAndFails()
        {
            await UploadAsync("/photos/a.txt", "on the shelf");
            Directory.CreateDirectory(_work.File("photos"));
            await File.WriteAllTextAsync(_work.File("photos/a.txt"), "local");
            await File.WriteAllTextAsync(_work.File("photos/b.txt"), "b");
            File.CreateSymbolicLink(_work.File("photos/link.txt"), _work.File("photos/b.txt"));

            CliRun run = await RunAsync("put", _work.File("photos"), "docs");

            Assert.Equal(CliApp.Failed, run.ExitCode);
            Assert.Contains($"{_work.File("photos/a.txt")}: ", run.Output, StringComparison.Ordinal);
            Assert.Contains($"{_work.File("photos/link.txt")}: a symbolic link", run.Output, StringComparison.Ordinal);
            Assert.Equal(new[] { "/photos/a.txt", "/photos/b.txt" }, (await Docs.ListAsync("/photos")).Files.Select(file => file.Path));
            Assert.Equal("on the shelf", await ReadAsync("/photos/a.txt"));
        }

        [Fact]
        public async Task Put_AFolderWithAType_FailsAsMisuse()
        {
            Directory.CreateDirectory(_work.File("photos"));

            CliRun run = await RunAsync("put", _work.File("photos"), "docs:/", "--type", "image/png");

            Assert.Equal((CliApp.Misused, "--type and --description are for one file, not a folder."), (run.ExitCode, run.Error));
            Assert.Empty((await Docs.ListAsync()).Directories);
        }

        [Fact]
        public async Task Tree_WithADepthAndALimit_ListsByPathAndHowToGetTheNextPage()
        {
            await UploadAsync("/a/b/deep.txt", "1");
            await UploadAsync("/a/one.txt", "22");
            await UploadAsync("/z.txt", "3");

            CliRun run = await RunAsync("tree", "docs:/a", "--depth", "1", "--limit", "1");

            Assert.Equal(new[] { "/a/b/", "More: add --after '/a/b'" }, run.Output.TrimEnd().Split(Environment.NewLine));
        }

        [Fact]
        public async Task Tree_WholeShelf_MarksDirectoriesAndSizesFiles()
        {
            await UploadAsync("/a/one.txt", "22");

            CliRun run = await RunAsync("tree", "docs");

            Assert.Equal(new[] { "/a/", "/a/one.txt  2 B" }, run.Output.TrimEnd().Split(Environment.NewLine));
        }

        [Fact]
        public async Task Get_DownloadDoesNotMatchItsHash_FailsAndLeavesNoFile()
        {
            using ScriptedHandler server = new ScriptedHandler(request =>
            {
                // get first asks whether the path is a file or a directory.
                if (request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal))
                {
                    ShelfFile record = new ShelfFile
                    {
                        Id = Guid.NewGuid(),
                        ShelfId = Guid.NewGuid(),
                        DirectoryId = Guid.NewGuid(),
                        Path = "/a.txt",
                        Name = "a.txt",
                        ContentType = "text/plain",
                        SizeBytes = 8,
                        Sha256 = new string('0', 64),
                        CreatedAt = DateTimeOffset.UtcNow,
                        UpdatedAt = DateTimeOffset.UtcNow,
                        Encrypted = false,
                    };
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(record, ByteShelfJsonContext.Default.ShelfFile), Encoding.UTF8, "application/json") };
                }

                HttpResponseMessage response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("tampered") };
                response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue($"\"{new string('0', 64)}\"");
                return response;
            });
            CliConfigStore store = new CliConfigStore(_work.File("config/config.json"));
            store.Save(new CliConfig { Server = "https://files.test/", Login = new KeyLogin { Key = "bsk_key" } });
            using ConfiguredClientSource clients = new ConfiguredClientSource(store, _ => null, server);

            CliRun run = await CliRun.RunAsync(clients, new[] { "get", "docs:/a.txt", _work.File("a.txt") });

            Assert.Equal(CliApp.Failed, run.ExitCode);
            Assert.Contains("SHA-256", run.Error, StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(_work.Path));
        }

        [Fact]
        public async Task Put_WithADescription_StoresIt()
        {
            await File.WriteAllTextAsync(_work.File("a.txt"), "a");

            await RunAsync("put", _work.File("a.txt"), "docs:/a.txt", "--description", "The signed copy");

            Assert.Equal("The signed copy", (await Docs.GetFileAsync("/a.txt")).Description);
        }

        [Fact]
        public async Task Describe_Text_SetsIt()
        {
            await UploadAsync("/a.txt", "a");

            CliRun described = await RunAsync("describe", "docs:/a.txt", "Signed copy\nby both");

            Assert.Equal((CliApp.Succeeded, "Described /a.txt"), (described.ExitCode, described.Output));
            Assert.Equal("Signed copy\nby both", (await Docs.GetFileAsync("/a.txt")).Description);
        }

        [Fact]
        public async Task Describe_SeveralFiles_SetsTheTextOnEach()
        {
            await UploadAsync("/a.txt", "a");
            await UploadAsync("/b/c.txt", "c");

            CliRun described = await RunAsync("describe", "docs:/a.txt", "docs:/b/c.txt", "/missing.txt", "Signed copy");

            Assert.Equal((CliApp.Failed, "1 of 3 refused."), (described.ExitCode, described.Error));
            Assert.Equal(
                new[] { "Described /a.txt", "Described /b/c.txt", "Did not describe /missing.txt: There is no file '/missing.txt' on this shelf. (not_found)" },
                described.Output.Split(Environment.NewLine));
            Assert.Equal(("Signed copy", "Signed copy"), ((await Docs.GetFileAsync("/a.txt")).Description, (await Docs.GetFileAsync("/b/c.txt")).Description));
        }

        [Fact]
        public async Task Describe_Clear_RemovesIt()
        {
            await UploadAsync("/a.txt", "a", description: "Signed copy");

            await RunAsync("describe", "docs:/a.txt", "--clear");

            Assert.Null((await Docs.GetFileAsync("/a.txt")).Description);
        }

        [Fact]
        public async Task Describe_ClearSeveral_RemovesEachOne()
        {
            await UploadAsync("/a.txt", "a", description: "Signed copy");
            await UploadAsync("/b.txt", "b", description: "Signed copy");

            CliRun run = await RunAsync("describe", "docs:/a.txt", "/b.txt", "--clear");

            Assert.Equal((CliApp.Succeeded, $"Removed the description of /a.txt{Environment.NewLine}Removed the description of /b.txt"), (run.ExitCode, run.Output));
            Assert.Equal(((string?)null, (string?)null), ((await Docs.GetFileAsync("/a.txt")).Description, (await Docs.GetFileAsync("/b.txt")).Description));
        }

        [Theory]
        [InlineData("docs:/a.txt")]
        [InlineData("--clear")]
        public async Task Describe_NoTextOrNoFile_FailsAsMisuseAndChangesNothing(string word)
        {
            await UploadAsync("/a.txt", "a", description: "Kept");

            CliRun run = await RunAsync("describe", word);

            Assert.Equal((CliApp.Misused, "Give the files' <shelf>:<path> and the description's <text>, or --clear to remove theirs."), (run.ExitCode, run.Error));
            Assert.Equal("Kept", (await Docs.GetFileAsync("/a.txt")).Description);
        }

        [Fact]
        public async Task React_SeveralFiles_GivesEachAndPrintsALinePerFile()
        {
            await UploadAsync("/a.txt", "a");
            await UploadAsync("/b/c.txt", "c");

            CliRun run = await RunAsync("react", "docs:/a.txt", "/b/c.txt", "/missing.txt", "TOLOOKAT");

            Assert.Equal((CliApp.Failed, "1 of 3 refused."), (run.ExitCode, run.Error));
            Assert.Equal(
                new[] { "Gave 👀 toLookAt to /a.txt  👀 1 (yours)", "Gave 👀 toLookAt to /b/c.txt  👀 1 (yours)", "Did not react to /missing.txt: There is no file '/missing.txt' on this shelf. (not_found)" },
                run.Output.Split(Environment.NewLine));
            Assert.Equal(FileReaction.ToLookAt, Assert.Single((await Docs.GetFileAsync("/b/c.txt")).Reactions!).Reaction);
        }

        [Fact]
        public async Task Unreact_TakesBackOnlyYours()
        {
            await UploadAsync("/a.txt", "a");
            await (await _clients.OtherUserAsync("Bea", "docs")).SetReactionsAsync(SetReactionsRequest.ForPaths(new[] { "/a.txt" }, FileReaction.Done, given: true));
            await RunAsync("react", "docs:/a.txt", "done");

            CliRun run = await RunAsync("unreact", "docs:/a.txt", "done");

            Assert.Equal((CliApp.Succeeded, "Took back ✅ done from /a.txt  ✅ 1"), (run.ExitCode, run.Output));
            ReactionCount left = Assert.Single((await Docs.GetFileAsync("/a.txt")).Reactions!);
            Assert.Equal((1, false), (left.Count, left.Mine));
        }

        [Fact]
        public async Task React_Json_PrintsEachFilesResult()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("react", "docs:/a.txt", "love", "--json");

            ReactionResult result = Assert.Single(JsonSerializer.Deserialize(run.Output, ByteShelfJsonContext.Default.IReadOnlyListReactionResult)!);
            Assert.Equal(("/a.txt", FileReaction.Love), (result.Path, Assert.Single(result.File!.Reactions!).Reaction));
        }

        [Theory]
        [InlineData("docs:/a.txt")]
        [InlineData("love")]
        public async Task React_NoFileOrNoReaction_FailsAsMisuse(string word)
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("react", word);

            Assert.Equal((CliApp.Misused, $"Give the files' <shelf>:<path> and the reaction, one of {TextFormat.ReactionKinds}."), (run.ExitCode, run.Error));
            Assert.Null((await Docs.GetFileAsync("/a.txt")).Reactions);
        }

        [Fact]
        public async Task React_AKindThereIsNot_FailsAsMisuseNamingTheKinds()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("react", "docs:/a.txt", "meh");

            Assert.Equal((CliApp.Misused, $"'meh' is none of the reactions: {TextFormat.ReactionKinds}."), (run.ExitCode, run.Error));
        }

        [Fact]
        public async Task Find_ReactionAndMyReaction_FindAnyonesOrOnlyYours()
        {
            await UploadAsync("/a.txt", "a");
            await UploadAsync("/b.txt", "b");
            await UploadAsync("/c.txt", "c");
            await (await _clients.OtherUserAsync("Bea", "docs")).SetReactionsAsync(SetReactionsRequest.ForPaths(new[] { "/b.txt" }, FileReaction.Good, given: true));
            await RunAsync("react", "docs:/a.txt", "good");

            CliRun anyones = await RunAsync("find", "docs", "--reaction", "good");
            CliRun yours = await RunAsync("find", "docs", "--my-reaction", "good");

            Assert.Equal(new[] { "/a.txt", "/b.txt" }, anyones.Output.Split(Environment.NewLine).Select(line => line.Split("  ")[0]));
            Assert.Equal(new[] { "/a.txt" }, yours.Output.Split(Environment.NewLine).Select(line => line.Split("  ")[0]));
            Assert.EndsWith("👍 1 (yours)", yours.Output, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Stat_AFileWithReactions_PrintsWhoGaveEachKind()
        {
            await UploadAsync("/a.txt", "a");
            await (await _clients.OtherUserAsync("Bea", "docs")).SetReactionsAsync(SetReactionsRequest.ForPaths(new[] { "/a.txt" }, FileReaction.Funny, given: true));
            await RunAsync("react", "docs:/a.txt", "love");
            await RunAsync("react", "docs:/a.txt", "funny");

            CliRun run = await RunAsync("stat", "docs:/a.txt");

            string[] expected = ["reactions    ❤️ love  Admin (you)", "             😂 funny  Bea, Admin (you)"];
            Assert.Contains(string.Join(Environment.NewLine, expected), run.Output, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Share_WithExpires_PrintsTheLinkThenWhenItRunsOut()
        {
            await UploadAsync("/a.txt", "a");
            DateTimeOffset before = DateTimeOffset.UtcNow;

            CliRun run = await RunAsync("share", "docs:/a.txt", "--expires", "2h", "--json");

            ShareLink link = JsonSerializer.Deserialize(run.Output, ByteShelfJsonContext.Default.ShareLink)!;
            Assert.InRange(link.ExpiresAt, before.AddHours(2), DateTimeOffset.UtcNow.AddHours(2));
        }

        [Fact]
        public async Task Share_AsText_PrintsTheLinkAloneOnItsFirstLineThenWhenItRunsOut()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("share", "docs:/a.txt");

            string[] lines = run.Output.TrimEnd().Split(Environment.NewLine);
            Guid linkId = Assert.Single(await Docs.GetLinksAsync()).Id;
            Assert.Matches("^https?://[^ ]+$", lines[0]);
            Assert.StartsWith("Opens as the file's contents, for anyone who has it until ", lines[1], StringComparison.Ordinal);
            Assert.EndsWith($", unless revoked sooner: its id is {linkId:D}.", lines[1], StringComparison.Ordinal);
        }

        [Fact]
        public async Task Share_OpensPageAndAFolder_PrintWhatEachOpensAs()
        {
            await UploadAsync("/photos/a.txt", "a");

            CliRun page = await RunAsync("share", "docs:/photos/a.txt", "--opens", "page");
            CliRun folder = await RunAsync("share", "docs:/photos");

            Assert.StartsWith("Opens as a page that shows the file, with a Download button, for anyone ", page.Output.Split(Environment.NewLine)[1], StringComparison.Ordinal);
            Assert.StartsWith("Opens as a page to browse, view and download what is under the folder, but anything encrypted, for anyone ", folder.Output.Split(Environment.NewLine)[1], StringComparison.Ordinal);
            Assert.Equal(new[] { ShareOpens.Page, ShareOpens.Page }, (await Docs.GetLinksAsync()).Cast<ShareLinkListing>().Select(link => link.Opens));
        }

        [Fact]
        public async Task LinkList_AsText_PrintsEachLinkWithItsIdReachMakerAndExpiry()
        {
            await UploadAsync("/a.txt", "a");
            ShareLink share = await Docs.CreateShareLinkAsync("/a.txt");
            UploadLink upload = await Docs.CreateUploadLinkAsync("/in/b.txt", new UploadLinkOptions { Overwrite = true });
            await Docs.DeleteFileAsync("/a.txt");

            CliRun run = await RunAsync("link", "list", "docs");

            Assert.Equal(
                new[]
                {
                    $"{upload.Id:D}  stores /in/b.txt, replacing a file there  by Admin (you)  until {TextFormat.Time(upload.ExpiresAt)}",
                    $"{share.Id:D}  shares a file in the trash as the file  by Admin (you)  until {TextFormat.Time(share.ExpiresAt)}",
                },
                run.Output.TrimEnd().Split(Environment.NewLine));
        }

        [Fact]
        public async Task LinkList_NoLinks_SaysSo()
        {
            CliRun run = await RunAsync("link", "list", "docs");

            Assert.Equal("No links.", run.Output.TrimEnd());
        }

        [Fact]
        public async Task LinkRevoke_ItsId_EndsTheLink()
        {
            UploadLink link = await Docs.CreateUploadLinkAsync("/a.txt");

            CliRun run = await RunAsync("link", "revoke", "docs", link.Id.ToString("D"));

            Assert.Equal((CliApp.Succeeded, "Revoked the link."), (run.ExitCode, run.Output.TrimEnd()));
            Assert.Empty(await Docs.GetLinksAsync());
        }

        [Fact]
        public async Task LinkRevoke_NotAnId_FailsAsMisuseSayingWhereIdsAre()
        {
            CliRun run = await RunAsync("link", "revoke", "docs", "first");

            Assert.Equal(CliApp.Misused, run.ExitCode);
            Assert.Contains("'byteshelf link list docs' lists them", run.Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Share_ExpiresNotALifetime_FailsAsMisuse()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("share", "docs:/a.txt", "--expires", "8d");

            Assert.Equal((CliApp.Misused, "'8d' is not how long a link may work: from 1 minute to 7 days."), (run.ExitCode, run.Error));
        }

        [Fact]
        public async Task Find_NextPageAfterAPathWithAQuote_ShowsItQuotedForTheShell()
        {
            await UploadAsync("/it's.txt", "a");
            await UploadAsync("/z.txt", "b");

            CliRun run = await RunAsync("find", "docs", "--limit", "1");

            Assert.EndsWith("More: add --after '/it'\\''s.txt'", run.Output.TrimEnd(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task Find_TextAndType_PrintsTheMatchesAndHowToGetTheNextPage()
        {
            await UploadAsync("/2026/march-invoice.pdf", "a");
            await UploadAsync("/2026/april-invoice.pdf", "b");
            await UploadAsync("/2026/invoice-notes.txt", "c");

            CliRun run = await RunAsync("find", "docs:/2026", "INVOICE", "--type", "application/*", "--limit", "1");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            string[] lines = run.Output.TrimEnd().Split(Environment.NewLine);
            Assert.StartsWith("/2026/april-invoice.pdf  1 B", lines[0], StringComparison.Ordinal);
            Assert.Equal("More: add --after '/2026/april-invoice.pdf'", lines[1]);
        }

        [Fact]
        public async Task FindDuplicates_TypeAndLimit_PrintsAGroupAndHowToGetTheNextPage()
        {
            await UploadAsync("/scans/a.pdf", "same");
            await UploadAsync("/scans/b.pdf", "same");
            await UploadAsync("/scans/c.pdf", "copy");
            await UploadAsync("/scans/d.pdf", "copy");
            await UploadAsync("/scans/a.txt", "same");

            CliRun run = await RunAsync("find-duplicates", "docs:/scans", "--type", "application/pdf", "--limit", "1");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            string[] lines = run.Output.TrimEnd().Split(Environment.NewLine);
            Assert.Equal(4, lines.Length);
            Assert.StartsWith("2 copies of 4 B, 4 B repeated  sha256 ", lines[0], StringComparison.Ordinal);
            Assert.StartsWith("More: add --after '4:", lines[3], StringComparison.Ordinal);
        }

        [Fact]
        public async Task Find_TimeThatIsNotOne_FailsAsMisuse()
        {
            CliRun run = await RunAsync("find", "docs", "--created-from", "yesterday");

            Assert.Equal(CliApp.Misused, run.ExitCode);
            Assert.StartsWith("--created-from takes a date or time such as ", run.Error, StringComparison.Ordinal);
            Assert.EndsWith(", not 'yesterday'.", run.Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Find_MetadataOption_IsAskedOfTheShelf()
        {
            await UploadAsync("/scan-0.pdf", "a");

            // The in-memory shelf reads no contents, so a metadata criterion that reaches it matches
            // nothing. The name holds the option's value, so a value read as search text would find it.
            CliRun all = await RunAsync("find", "docs");
            CliRun withPages = await RunAsync("find", "docs", "--min-pages", "0");

            Assert.StartsWith("/scan-0.pdf", all.Output, StringComparison.Ordinal);
            Assert.Equal((CliApp.Succeeded, "No files found."), (withPages.ExitCode, withPages.Output.Trim()));
        }

        [Fact]
        public async Task FindDuplicates_MetadataOption_IsAskedOfTheShelf()
        {
            await UploadAsync("/a.pdf", "same");
            await UploadAsync("/b.pdf", "same");

            // The in-memory shelf reads no contents, so a metadata criterion that reaches it matches nothing.
            CliRun all = await RunAsync("find-duplicates", "docs");
            CliRun withGps = await RunAsync("find-duplicates", "docs", "--has-gps");

            Assert.StartsWith("2 copies of 4 B", all.Output, StringComparison.Ordinal);
            Assert.Equal(CliApp.Succeeded, withGps.ExitCode);
            Assert.DoesNotContain("copies of", withGps.Output, StringComparison.Ordinal);
        }

        // Both options in one test rather than a theory: they share the files, and a failed assertion's
        // line already says which option broke.
        [Fact]
        public async Task Find_DescriptionOptions_FindOnlyUndescribedOrOnlyDescribedFiles()
        {
            await UploadAsync("/described.txt", "a");
            await Docs.SetDescriptionAsync("/described.txt", "The March invoice");
            await UploadAsync("/bare.txt", "b");

            CliRun undescribed = await RunAsync("find", "docs", "--no-description");
            CliRun described = await RunAsync("find", "docs", "--has-description");

            Assert.StartsWith("/bare.txt", undescribed.Output, StringComparison.Ordinal);
            Assert.DoesNotContain("described.txt", undescribed.Output, StringComparison.Ordinal);
            Assert.StartsWith("/described.txt", described.Output, StringComparison.Ordinal);
            Assert.DoesNotContain("bare.txt", described.Output, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Find_BothDescriptionOptions_FailsAsMisuse()
        {
            CliRun run = await RunAsync("find", "docs", "--has-description", "--no-description");

            Assert.Equal(CliApp.Misused, run.ExitCode);
            Assert.Equal("--has-description and --no-description cannot both be given.", run.Error.Trim());
        }

        [Fact]
        public async Task Find_DurationThatIsNotSeconds_FailsAsMisuse()
        {
            CliRun run = await RunAsync("find", "docs", "--min-duration", "1m");

            Assert.Equal(CliApp.Misused, run.ExitCode);
            Assert.Equal("--min-duration takes a number of seconds, such as 90 or 1.5, not '1m'.", run.Error.Trim());
        }

        [Fact]
        public async Task Stat_AFileInText_SaysItsContentsAreNotRead()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("stat", "docs:/a.txt");

            Assert.Contains("metadata     not read for this type of file", run.Output, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Stat_FieldsAPluginDeclares_PrintsThemUnderIt()
        {
            await UploadAsync("/a.txt", "a");
            await Docs.SetPluginDocumentAsync("/a.txt", "notes", PluginDocument.Parse("{\"caption\":\"two\\nlines\",\"rating\":4,\"done\":true}"), null);

            CliRun run = await RunAsync("stat", "docs:/a.txt");

            string[] expected = ["Notes (notes)", "  Caption (caption): two", "    lines", "  Rating (rating): 4", "  Done (done): yes"];
            Assert.EndsWith(string.Join(Environment.NewLine, expected), run.Output.TrimEnd(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task Stat_LongTextOfAPlugin_IsWhole()
        {
            string caption = new string('x', 5000);
            await UploadAsync("/a.txt", "a");
            await Docs.SetPluginDocumentAsync("/a.txt", "notes", PluginDocument.Parse($"{{\"caption\":\"{caption}\"}}"), null);

            CliRun run = await RunAsync("stat", "docs:/a.txt");

            Assert.EndsWith($"  Caption (caption): {caption}", run.Output.TrimEnd(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task Stat_PluginWithNoFieldThatHasAValue_PrintsNothingOfIt()
        {
            await UploadAsync("/a.txt", "a");
            await Docs.SetPluginDocumentAsync("/a.txt", "notes", PluginDocument.Parse("{\"undeclared\":1}"), null);

            CliRun run = await RunAsync("stat", "docs:/a.txt");

            Assert.DoesNotContain("Notes", run.Output, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("find")]
        [InlineData("find-duplicates")]
        public async Task Find_SeveralPluginFields_FindsTheFilesThatMeetThemAll(string command)
        {
            foreach ((string path, string document) in new[]
            {
                ("/a.txt", "{\"rating\":4,\"due\":\"2026-01-01T00:00:00Z\"}"),
                ("/b.txt", "{\"rating\":5,\"due\":\"2026-01-01T00:00:00Z\"}"),
                ("/c.txt", "{\"rating\":5}"),
            })
            {
                await UploadAsync(path, "same");
                await Docs.SetPluginDocumentAsync(path, "notes", PluginDocument.Parse(document), null);
            }

            CliRun run = await RunAsync(command, "docs", "--plugin-field", "notes.rating=4..", "--plugin-field", "notes.due=2026-01-01..2026-01-02");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Contains("/a.txt", run.Output, StringComparison.Ordinal);
            Assert.Contains("/b.txt", run.Output, StringComparison.Ordinal);
            Assert.DoesNotContain("/c.txt", run.Output, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("rating")]
        [InlineData("notes.rating=x")]
        public async Task Find_PluginFieldThatIsNoFilter_FailsAsMisuse(string filter)
        {
            CliRun run = await RunAsync("find", "docs", "--plugin-field", filter);

            Assert.Equal(CliApp.Misused, run.ExitCode);
            Assert.Contains("is not a filter on a plugin's field", run.Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Find_PluginFieldNotDeclared_FailsNamingWhatIs()
        {
            CliRun run = await RunAsync("find", "docs", "--plugin-field", "notes.width");

            Assert.Equal(CliApp.Failed, run.ExitCode);
            Assert.Contains("it declares: caption, rating, due, done", run.Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Stat_AFileOrADirectory_PrintsItsRecord()
        {
            ShelfFile file = await UploadAsync("/a/b.txt", "b");

            CliRun ofFile = await RunAsync("stat", "docs:/a/b.txt", "--json");
            CliRun ofDirectory = await RunAsync("stat", "docs:/a", "--json");

            Assert.Equal(file.Id, JsonSerializer.Deserialize(ofFile.Output, ByteShelfJsonContext.Default.ShelfFile)!.Id);
            Assert.Equal("/a", JsonSerializer.Deserialize(ofDirectory.Output, ByteShelfJsonContext.Default.ShelfDirectory)!.Path);
        }

        [Fact]
        public async Task Mkdir_CreatesItWithItsParents()
        {
            CliRun run = await RunAsync("mkdir", "docs:/a/b");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal("b", Assert.Single((await Docs.ListAsync("/a")).Directories).Directory.Name);
        }

        [Fact]
        public async Task Mv_AFile_MovesTheFile()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("mv", "docs:/a.txt", "/archive/b.txt");

            Assert.Equal((CliApp.Succeeded, "Moved /a.txt to /archive/b.txt"), (run.ExitCode, run.Output));
            Assert.Equal("a", await ReadAsync("/archive/b.txt"));
        }

        [Fact]
        public async Task Mv_ADirectory_MovesEverythingInIt()
        {
            await UploadAsync("/photos/a.jpg", "a");

            CliRun run = await RunAsync("mv", "docs:/photos", "/archive/photos");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal("a", await ReadAsync("/archive/photos/a.jpg"));
        }

        [Fact]
        public async Task Mv_ToAPathWrittenWithItsShelf_MovesTheFileThereOnItsShelf()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("mv", "docs:/a.txt", "docs:/archive/b.txt");

            Assert.Equal((CliApp.Succeeded, "Moved /a.txt to /archive/b.txt"), (run.ExitCode, run.Output));
            Assert.Equal("a", await ReadAsync("/archive/b.txt"));
        }

        [Fact]
        public async Task Mv_ToAnotherShelf_FailsAsMisuseAndMovesNothing()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("mv", "docs:/a.txt", "photos:/a.txt");

            Assert.Equal((CliApp.Misused, "'photos:/a.txt' is on the shelf 'photos', not 'docs'. Start it with / to keep the colon in a name: '/photos:/a.txt'."), (run.ExitCode, run.Error));
            Assert.Equal("a", await ReadAsync("/a.txt"));
        }

        [Fact]
        public async Task Mv_ToAPathStartingWithASlash_KeepsAColonInTheName()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("mv", "docs:/a.txt", "/notes:2026.txt");

            Assert.Equal((CliApp.Succeeded, "Moved /a.txt to /notes:2026.txt"), (run.ExitCode, run.Output));
            Assert.Equal("a", await ReadAsync("/notes:2026.txt"));
        }

        [Fact]
        public async Task Mv_SeveralSources_MovesEachIntoTheLastInOrder()
        {
            await UploadAsync("/a.txt", "a");
            await UploadAsync("/photos/b.jpg", "b");

            CliRun run = await RunAsync("mv", "docs:/a.txt", "/photos", "docs:/archive");

            Assert.Equal(
                (CliApp.Succeeded, $"Moved /a.txt to /archive/a.txt{Environment.NewLine}Moved /photos to /archive/photos"),
                (run.ExitCode, run.Output));
            Assert.Equal(("a", "b"), (await ReadAsync("/archive/a.txt"), await ReadAsync("/archive/photos/b.jpg")));
        }

        [Fact]
        public async Task Mv_OneSourceToAPathEndingInASlash_MovesItIntoThatDirectory()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("mv", "docs:/a.txt", "/archive/");

            Assert.Equal((CliApp.Succeeded, "Moved /a.txt to /archive/a.txt"), (run.ExitCode, run.Output));
            Assert.Equal("a", await ReadAsync("/archive/a.txt"));
        }

        [Fact]
        public async Task Mv_NoNewPath_FailsAsMisuseAndMovesNothing()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("mv", "docs:/a.txt");

            Assert.Equal((CliApp.Misused, "Missing <new-path>."), (run.ExitCode, run.Error));
            Assert.Equal("a", await ReadAsync("/a.txt"));
        }

        [Fact]
        public async Task Mv_ASourceRefused_MovesTheRestAndFailsCountingIt()
        {
            await UploadAsync("/a.txt", "a");
            await UploadAsync("/b.txt", "b");
            await UploadAsync("/archive/b.txt", "taken");

            CliRun run = await RunAsync("mv", "docs:/a.txt", "/b.txt", "/archive", "--json");

            IReadOnlyList<EntryMoveResult> results = JsonSerializer.Deserialize(run.Output, ByteShelfJsonContext.Default.IReadOnlyListEntryMoveResult)!;
            Assert.Equal((CliApp.Failed, "1 of 2 refused."), (run.ExitCode, run.Error));
            Assert.Equal(("/archive/a.txt", ErrorCodes.Conflict), (results[0].File!.Path, results[1].Error!.Code));
            Assert.Equal("b", await ReadAsync("/b.txt"));
        }

        [Fact]
        public async Task Rm_ThenRestoreWithTheDeletionId_PutsItBack()
        {
            await UploadAsync("/a/b.txt", "b");

            CliRun removed = await RunAsync("rm", "docs:/a", "--json");
            TrashEntry entry = JsonSerializer.Deserialize(removed.Output, ByteShelfJsonContext.Default.TrashEntry)!;
            CliRun restored = await RunAsync("restore", "docs", entry.DeletionId.ToString());

            Assert.Equal((TrashEntryKind.Directory, CliApp.Succeeded), (entry.Kind, restored.ExitCode));
            Assert.Equal("b", await ReadAsync("/a/b.txt"));
        }

        [Fact]
        public async Task Rm_NothingThere_FailsWithNotFound()
        {
            CliRun run = await RunAsync("rm", "docs:/missing");

            Assert.Equal(CliApp.Failed, run.ExitCode);
            Assert.Contains("Neither a file nor a directory", run.Error, StringComparison.Ordinal);
            Assert.EndsWith($"({ErrorCodes.NotFound})", run.Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Trash_ThenEmptyTrash_ListsThenForgetsTheDeletion()
        {
            await UploadAsync("/a.txt", "a");
            TrashEntry deleted = await Docs.DeleteFileAsync("/a.txt");

            CliRun listed = await RunAsync("trash", "docs");
            CliRun emptied = await RunAsync("empty-trash", "docs");

            Assert.StartsWith(deleted.DeletionId.ToString("D"), listed.Output, StringComparison.Ordinal);
            Assert.Equal((CliApp.Succeeded, "Emptied the trash."), (emptied.ExitCode, emptied.Output));
            Assert.Empty(await Docs.GetTrashAsync());
        }

        [Fact]
        public async Task GetDeleted_AFile_SavesItAndLeavesItInTheTrash()
        {
            await UploadAsync("/reports/q3.txt", "q3");
            TrashEntry deleted = await Docs.DeleteFileAsync("/reports/q3.txt");

            CliRun run = await RunAsync("get-deleted", "docs", deleted.DeletionId.ToString(), _work.Path);

            Assert.Equal((CliApp.Succeeded, $"Saved {_work.File("q3.txt")}"), (run.ExitCode, run.Output));
            Assert.Equal("q3", await File.ReadAllTextAsync(_work.File("q3.txt")));
            Assert.Single(await Docs.GetTrashAsync());
        }

        [Fact]
        public async Task GetDeleted_ADirectory_SavesEverythingItTookWithThePathsItHad()
        {
            await UploadAsync("/photos/a.jpg", "a");
            await UploadAsync("/photos/2026/b.jpg", "b");
            await Docs.CreateDirectoryAsync("/photos/empty");
            TrashEntry deleted = await Docs.DeleteDirectoryAsync("/photos");

            CliRun run = await RunAsync("get-deleted", "docs", deleted.DeletionId.ToString(), _work.Path);

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal(
                ("a", "b", true),
                (await File.ReadAllTextAsync(_work.File("photos/a.jpg")), await File.ReadAllTextAsync(_work.File("photos/2026/b.jpg")), Directory.Exists(_work.File("photos/empty"))));
        }

        [Fact]
        public async Task GetDeleted_AFileToStdout_WritesItsContents()
        {
            await UploadAsync("/reports/q3.txt", "q3 figures");
            TrashEntry deleted = await Docs.DeleteFileAsync("/reports/q3.txt");

            CliRun run = await RunAsync("get-deleted", "docs", deleted.DeletionId.ToString(), "-");

            Assert.Equal((CliApp.Succeeded, "q3 figures"), (run.ExitCode, Encoding.UTF8.GetString(run.BinaryOutput)));
        }

        [Fact]
        public async Task GetDeleted_APathInADeletedDirectory_SavesOnlyWhatItTookThere()
        {
            await UploadAsync("/photos/a.jpg", "a");
            await UploadAsync("/photos/2026/b.jpg", "b");
            TrashEntry deleted = await Docs.DeleteDirectoryAsync("/photos");

            CliRun run = await RunAsync("get-deleted", "docs", deleted.DeletionId.ToString(), _work.Path, "--path", "/photos/2026");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal(("b", false), (await File.ReadAllTextAsync(_work.File("2026/b.jpg")), File.Exists(_work.File("a.jpg"))));
        }

        [Fact]
        public async Task GetDeleted_ADirectoryToStdout_FailsAsMisuse()
        {
            await UploadAsync("/photos/a.jpg", "a");
            TrashEntry deleted = await Docs.DeleteDirectoryAsync("/photos");

            CliRun run = await RunAsync("get-deleted", "docs", deleted.DeletionId.ToString(), "-");

            Assert.Equal((CliApp.Misused, "'/photos' was a directory; save it to a local folder, not to stdout."), (run.ExitCode, run.Error));
        }

        [Fact]
        public async Task GetDeleted_NoSuchDeletion_FailsWithNotFound()
        {
            CliRun run = await RunAsync("get-deleted", "docs", Guid.NewGuid().ToString(), _work.Path);

            Assert.Equal(CliApp.Failed, run.ExitCode);
            Assert.Contains("(not_found)", run.Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Ls_WithJson_PrintsTheListing()
        {
            await UploadAsync("/a.txt", "a");

            CliRun run = await RunAsync("ls", "docs", "--json");

            DirectoryListing listing = JsonSerializer.Deserialize(run.Output, ByteShelfJsonContext.Default.DirectoryListing)!;
            Assert.Equal("a.txt", Assert.Single(listing.Files).Name);
        }

        [Fact]
        public async Task Json_CommandWithoutAResult_PrintsNothing()
        {
            CliRun run = await RunAsync("empty-trash", "docs", "--json");

            Assert.Equal((CliApp.Succeeded, string.Empty), (run.ExitCode, run.Output));
        }

        [Fact]
        public async Task Shelves_ListsEveryShelfWithItsUsage()
        {
            await _clients.Client.CreateShelfAsync("photos");

            CliRun run = await RunAsync("shelves");

            Assert.Equal(new[] { "docs  0 B used  0 files", "photos  0 B used  0 files" }, run.Output.Split(Environment.NewLine));
        }

        [Fact]
        public async Task ShelfCreate_WithAQuota_ThenInfoShowsIt()
        {
            await RunAsync("shelf", "create", "photos", "--quota", "2048");

            CliRun run = await RunAsync("shelf", "info", "photos");

            Assert.Equal((CliApp.Succeeded, "photos  0 B of 2 KiB used  0 files"), (run.ExitCode, run.Output));
        }

        [Fact]
        public async Task ShelfUpdate_OnlyANewName_KeepsTheQuota()
        {
            await Docs.UpdateAsync("docs", 1000);

            CliRun run = await RunAsync("shelf", "update", "docs", "--name", "papers");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Equal(1000, (await _clients.Client.Shelf("papers").GetInfoAsync()).QuotaBytes);
        }

        [Fact]
        public async Task ShelfUpdate_NoQuota_RemovesIt()
        {
            await Docs.UpdateAsync("docs", 1000);

            CliRun run = await RunAsync("shelf", "update", "docs", "--no-quota");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Null((await Docs.GetInfoAsync()).QuotaBytes);
        }

        [Fact]
        public async Task ShelfDelete_EmptyShelf_RemovesIt()
        {
            CliRun run = await RunAsync("shelf", "delete", "docs");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Empty(await _clients.Client.GetShelvesAsync());
        }

        [Fact]
        public async Task WhoAmI_AsAUser_SaysWhoAndWhere()
        {
            CliRun run = await RunAsync("whoami");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.StartsWith("memory as admin", run.Output, StringComparison.Ordinal);
            Assert.Contains(_clients.Client.CurrentUser.Email, run.Output, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Version_SignedIn_PrintsTheClisAndTheServersVersion()
        {
            CliRun run = await RunAsync("version");

            ServerVersion server = await _clients.Client.GetServerVersionAsync();
            Assert.Equal((CliApp.Succeeded, $"byteshelf {CliRelease}{Environment.NewLine}server {server.Version} at memory as admin"), (run.ExitCode, run.Output));
        }

        [Fact]
        public async Task Version_Json_PrintsBothVersionsAsOneObject()
        {
            CliRun run = await RunAsync("version", "--json");

            using JsonDocument printed = JsonDocument.Parse(run.Output);
            ServerVersion server = await _clients.Client.GetServerVersionAsync();
            Assert.Equal(
                (CliRelease, server.Version, server.VersionId),
                (printed.RootElement.GetProperty("cli").GetString(), printed.RootElement.GetProperty("server").GetProperty("version").GetString(), printed.RootElement.GetProperty("server").GetProperty("versionId").GetString()));
        }

        [Theory]
        [InlineData(false, "byteshelf {0}")]
        [InlineData(true, "{{\"cli\":\"{0}\",\"server\":null}}")]
        public async Task Version_NoConnection_PrintsOnlyTheClisAndSucceeds(bool json, string expected)
        {
            using ConfiguredClientSource clients = new ConfiguredClientSource(new CliConfigStore(_work.File("config/config.json")), _ => null);

            CliRun run = await CliRun.RunAsync(clients, json ? new[] { "version", "--json" } : new[] { "version" });

            Assert.Equal((CliApp.Succeeded, string.Format(CultureInfo.InvariantCulture, expected, CliRelease), string.Empty), (run.ExitCode, run.Output, run.Error));
        }

        [Theory]
        [InlineData(false, "byteshelf {0}")]
        [InlineData(true, "{{\"cli\":\"{0}\",\"server\":null}}")]
        public async Task Version_ServerUnreachable_PrintsTheClisAndFailsSayingWhy(bool json, string expected)
        {
            using ScriptedHandler unreachable = new ScriptedHandler(_ => throw new HttpRequestException("No route to host."));
            using ConfiguredClientSource clients = KeyClients(unreachable);

            CliRun run = await CliRun.RunAsync(clients, json ? new[] { "version", "--json" } : new[] { "version" });

            Assert.Equal(
                (CliApp.Failed, string.Format(CultureInfo.InvariantCulture, expected, CliRelease), "Could not reach the server: No route to host."),
                (run.ExitCode, run.Output, run.Error));
        }

        [Theory]
        [InlineData("no config folder", "BYTESHELF_CONFIG")]
        [InlineData("server without a key", "BYTESHELF_KEY must be too")]
        public async Task Version_LoginCannotBeRead_PrintsTheClisAndFailsAsMisuse(string cause, string expectedError)
        {
            using ConfiguredClientSource clients = cause == "no config folder"
                ? new ConfiguredClientSource(new CliConfigStore(null), _ => null)
                : new ConfiguredClientSource(new CliConfigStore(_work.File("config/config.json")), name => name == ConfiguredClientSource.ServerVariable ? "https://files.test/" : null);

            CliRun run = await CliRun.RunAsync(clients, new[] { "version" });

            Assert.Equal((CliApp.Misused, $"byteshelf {CliRelease}"), (run.ExitCode, run.Output));
            Assert.Contains(expectedError, run.Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Version_ServerRefusesTheLogin_FailsSayingWhy()
        {
            using ScriptedHandler refusing = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
            using ConfiguredClientSource clients = KeyClients(refusing);

            CliRun run = await CliRun.RunAsync(clients, new[] { "version" });

            Assert.Equal((CliApp.Failed, $"byteshelf {CliRelease}"), (run.ExitCode, run.Output));
            Assert.Contains($"({ErrorCodes.Unauthenticated})", run.Error, StringComparison.Ordinal);
            Assert.Equal(new[] { "GET https://files.test/api/version/release bsk_key" }, refusing.Requests);
        }

        [Fact]
        public async Task Version_ServerOlderThanTheReleaseRoute_FailsSayingItIsOlder()
        {
            // How a server before 2.3.0 answers any /api path it does not have: a bare 404 (MapSpaFallback).
            using ScriptedHandler older = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
            using ConfiguredClientSource clients = KeyClients(older);

            CliRun run = await CliRun.RunAsync(clients, new[] { "version" });

            Assert.Equal(
                (CliApp.Failed, $"byteshelf {CliRelease}", "The server is older than 2.3.0, the first to answer its version."),
                (run.ExitCode, run.Output, run.Error));
        }

        [Fact]
        public async Task Passwd_ReadsBothPasswordsFromStandardInput()
        {
            CliRun run = await RunAsync(new[] { "passwd" }, input: $"password-for-tests{Environment.NewLine}a-new-password{Environment.NewLine}");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            await _clients.Client.ChangePasswordAsync("a-new-password", "password-for-tests");
        }

        [Fact]
        public async Task Passwd_NothingOnStandardInput_FailsAsMisuse()
        {
            CliRun run = await RunAsync("passwd");

            Assert.Equal((CliApp.Misused, "No current password was given: type it at a terminal, or give it as a line of standard input."), (run.ExitCode, run.Error));
        }

        [Fact]
        public async Task Passwd_OnlyTheCurrentPasswordOnStandardInput_FailsAsMisuseAskingForTheNewOne()
        {
            CliRun run = await RunAsync(new[] { "passwd" }, input: $"password-for-tests{Environment.NewLine}");

            Assert.Equal((CliApp.Misused, "No new password was given: type it at a terminal, or give it as a line of standard input, after the current one."), (run.ExitCode, run.Error));
        }

        [Fact]
        public async Task UserCreate_ThenGrantByEmail_GivesThemAccess()
        {
            CliRun created = await CreateAdaAsync();
            CliRun granted = await RunAsync("grant", "docs", "ADA@example.com", "read-write");

            Assert.Equal((CliApp.Succeeded, CliApp.Succeeded), (created.ExitCode, granted.ExitCode));
            ShelfAccessGrant grant = Assert.Single(await Docs.GetGrantsAsync());
            Assert.Equal(("ada@example.com", ShelfAccessPermission.ReadWrite), (grant.Email, grant.Permission));
        }

        [Fact]
        public async Task Revoke_TakesTheAccessAway()
        {
            await CreateAdaAsync();
            await RunAsync("grant", "docs", "ada@example.com", "read");

            CliRun run = await RunAsync("revoke", "docs", "ada@example.com");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Empty(await Docs.GetGrantsAsync());
        }

        [Fact]
        public async Task UserAdmin_ThenNoAdmin_ChangesTheRole()
        {
            await CreateAdaAsync();

            CliRun madeAdmin = await RunAsync("user", "admin", "ada@example.com");
            IReadOnlyList<string> rolesAsAdmin = (await FindUserAsync("ada@example.com")).Roles;
            CliRun madeUser = await RunAsync("user", "no-admin", "ada@example.com");

            Assert.Equal((CliApp.Succeeded, CliApp.Succeeded), (madeAdmin.ExitCode, madeUser.ExitCode));
            Assert.Contains(UserRoles.Admin, rolesAsAdmin);
            Assert.Empty((await FindUserAsync("ada@example.com")).Roles);
        }

        [Fact]
        public async Task UserDelete_ByEmail_RemovesThem()
        {
            await CreateAdaAsync();

            CliRun run = await RunAsync("user", "delete", "ada@example.com");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.DoesNotContain(await _clients.Client.GetUsersAsync(), user => user.Email == "ada@example.com");
        }

        [Fact]
        public async Task KeyCreate_ShowsTheSecretThenNeverAgain()
        {
            CliRun created = await RunAsync("key", "create", "docs", "backup job", "add-only");
            CliRun listed = await RunAsync("keys", "docs");

            string secret = created.Output.Split(Environment.NewLine)[^1];
            Assert.StartsWith(ShelfKeys.SecretPrefix, secret, StringComparison.Ordinal);
            Assert.Contains("backup job  docs add-only", listed.Output, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, listed.Output, StringComparison.Ordinal);
        }

        [Fact]
        public async Task KeyDelete_KeyOnTwoShelves_DeletesItFromBoth()
        {
            CreatedShelfKey key = await KeyOnDocsAndPhotosAsync();

            CliRun run = await RunAsync("key", "delete", key.Key.Id.ToString());

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Empty(await Docs.GetKeysAsync());
            Assert.Empty(await _clients.Client.Shelf("photos").GetKeysAsync());
        }

        [Fact]
        public async Task KeyGrant_AnotherShelf_ListsTheKeyWithBothShelves()
        {
            await _clients.Client.CreateShelfAsync("photos");
            CreatedShelfKey key = await Docs.CreateKeyAsync("job", ShelfPermission.Read);

            CliRun granted = await RunAsync("key", "grant", key.Key.Id.ToString(), "photos", "add-only");
            CliRun listed = await RunAsync("keys", "photos");

            Assert.Equal(CliApp.Succeeded, granted.ExitCode);
            Assert.Contains($"photos  add-only  (key {key.Key.Id:D})", granted.Output, StringComparison.Ordinal);
            Assert.Contains("job  docs read, photos add-only", listed.Output, StringComparison.Ordinal);
        }

        [Fact]
        public async Task KeyUngrant_NotItsLastShelf_KeepsItOnTheOther()
        {
            CreatedShelfKey key = await KeyOnDocsAndPhotosAsync();

            CliRun run = await RunAsync("key", "ungrant", key.Key.Id.ToString(), "docs");

            Assert.Equal(CliApp.Succeeded, run.ExitCode);
            Assert.Empty(await Docs.GetKeysAsync());
            Assert.Equal("photos", Assert.Single(await _clients.Client.GetKeyGrantsAsync(key.Key.Id)).ShelfName);
        }

        [Fact]
        public async Task ServerRefusal_FailsWithItsCode()
        {
            CliRun run = await RunAsync("shelf", "create", "docs");

            Assert.Equal(CliApp.Failed, run.ExitCode);
            Assert.EndsWith($"({ErrorCodes.Conflict})", run.Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ServerUnreachable_FailsSayingSo()
        {
            using ScriptedHandler unreachable = new ScriptedHandler(_ => throw new HttpRequestException("No route to host."));
            using ConfiguredClientSource clients = KeyClients(unreachable);

            CliRun run = await CliRun.RunAsync(clients, new[] { "shelves" });

            Assert.Equal((CliApp.Failed, "Could not reach the server: No route to host."), (run.ExitCode, run.Error));
        }

        [Fact]
        public async Task Interrupted_AnswersTheInterruptCode()
        {
            using CancellationTokenSource interrupted = new CancellationTokenSource();
            await interrupted.CancelAsync();

            CliRun run = await CliRun.RunAsync(_clients, new[] { "put", "-", "docs:/a.txt" }, "text", interrupted.Token);

            Assert.Equal(CliApp.Interrupted, run.ExitCode);
        }

        [Theory]
        [InlineData("Missing <shelf:path>.", "ls")]
        [InlineData("Unexpected 'extra'.", "ls", "docs", "extra")]
        [InlineData("Unknown option --recursive.", "ls", "docs", "--recursive")]
        [InlineData("'shelf' needs a subcommand: shelf info, shelf create, shelf update, shelf delete.", "shelf")]
        [InlineData("Unknown command 'frobnicate'. Run 'byteshelf help' for the commands.", "frobnicate")]
        [InlineData("'Docs' is not a shelf name", "ls", "Docs:/")]
        [InlineData("is not a media type", "put", "-", "docs:/a.txt", "--type", "not a type")]
        [InlineData("Give --quota or --no-quota, not both.", "shelf", "update", "docs", "--quota", "5", "--no-quota")]
        [InlineData("Sign in with --email <email> or with --key, one of them.", "login", "https://files.test", "--email", "a@b.test", "--key")]
        [InlineData("Sign in with --email <email> or with --key, one of them.", "login", "https://files.test")]
        [InlineData("'nope' is not a deletion id", "restore", "docs", "nope")]
        [InlineData("'nope' is not a key id", "key", "delete", "nope")]
        [InlineData("'nope' is not a key id", "key", "grant", "nope", "docs", "read")]
        [InlineData("'write' is not a key's access; give read|add-only|read-write.", "key", "grant", "00000000-0000-0000-0000-000000000001", "docs", "write")]
        [InlineData("'write' is not an access; give read|read-write.", "grant", "docs", "a@b.test", "write")]
        public async Task Misuse_FailsWithTheUsageCodeAndSaysWhy(string message, params string[] commandLine)
        {
            CliRun run = await RunAsync(commandLine);

            Assert.Equal(CliApp.Misused, run.ExitCode);
            Assert.Contains(message, run.Error, StringComparison.Ordinal);
        }

        [Fact]
        public void Help_ListsEveryCommandOnce()
        {
            string help = new CliApp(_clients, new Terminal(TextReader.Null, TextWriter.Null, TextWriter.Null, false, () => Stream.Null, () => Stream.Null)).Help;

            Assert.Single(help.Split(Environment.NewLine), line => line.StartsWith("  key create <shelf>", StringComparison.Ordinal));
            Assert.Contains("--mcp", help, StringComparison.Ordinal);
        }

        /// <summary>Commands signed in to https://files.test/ with a key, sending to <paramref name="server"/>.</summary>
        private ConfiguredClientSource KeyClients(ScriptedHandler server)
        {
            CliConfigStore store = new CliConfigStore(_work.File("config/config.json"));
            store.Save(new CliConfig { Server = "https://files.test/", Login = new KeyLogin { Key = "bsk_key" } });
            return new ConfiguredClientSource(store, _ => null, server);
        }

        private Task<CliRun> RunAsync(params string[] commandLine)
        {
            return CliRun.RunAsync(_clients, commandLine);
        }

        private Task<CliRun> RunAsync(string[] commandLine, string input)
        {
            return CliRun.RunAsync(_clients, commandLine, input);
        }

        private Task<CliRun> CreateAdaAsync()
        {
            return RunAsync(new[] { "user", "create", "ada@example.com", "--name", "Ada" }, input: AdaPassword + Environment.NewLine);
        }

        /// <summary>A read key "job" on docs, given a new shelf "photos" to read too.</summary>
        private async Task<CreatedShelfKey> KeyOnDocsAndPhotosAsync()
        {
            await _clients.Client.CreateShelfAsync("photos");
            CreatedShelfKey key = await Docs.CreateKeyAsync("job", ShelfPermission.Read);
            await _clients.Client.Shelf("photos").SetKeyGrantAsync(key.Key.Id, ShelfPermission.Read);
            return key;
        }

        private Task<ShelfFile> UploadAsync(string path, string text, string? description = null)
        {
            return Docs.UploadAsync(path, new MemoryStream(Encoding.UTF8.GetBytes(text)), new UploadOptions { Description = description });
        }

        private async Task<string> ReadAsync(string path)
        {
            await using Stream content = await Docs.OpenReadAsync(path);
            using StreamReader reader = new StreamReader(content);
            return await reader.ReadToEndAsync();
        }

        private async Task<UserInfo> FindUserAsync(string email)
        {
            return (await _clients.Client.GetUsersAsync()).Single(user => user.Email == email);
        }
    }
}
