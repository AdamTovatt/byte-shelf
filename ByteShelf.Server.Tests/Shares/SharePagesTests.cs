using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ByteShelf.Server.Links.Services;
using ByteShelf.Server.Shares.Controllers;
using ByteShelf.Server.Shares.Models;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfClient.Encryption;
using ByteShelfCommon;

namespace ByteShelf.Server.Tests.Shares
{
    /// <summary>
    /// Share links that open as a page, and what their page reads through <c>/api/shares/{code}</c>: a link
    /// never reaches outside its file or folder, nor anything encrypted, and nothing answered names the
    /// shelf or a path from its root.
    /// </summary>
    public sealed class SharePagesTests : IAsyncLifetime
    {
        private const string IndexHtml = "<!doctype html><title>ByteShelf</title>";

        private readonly string _webRoot = Path.Combine(Path.GetTempPath(), "byteshelf-share-pages-" + Guid.NewGuid().ToString("N"));
        private ServerTestHost _host = null!;
        private ShelfInfo _shelf = null!;
        private ShelfFile _inside = null!;
        private ShelfFile _deeper = null!;
        private ShelfFile _underEncrypted = null!;
        private ShelfFile _encrypted = null!;
        private ShelfFile _outside = null!;

        public async Task InitializeAsync()
        {
            Directory.CreateDirectory(_webRoot);
            await File.WriteAllTextAsync(Path.Combine(_webRoot, "index.html"), IndexHtml);
            _host = await ServerTestHost.StartAsync(webRootPath: _webRoot);
            _shelf = await _host.CreateShelfAsync("docs");

            _inside = await PutAsync("/holiday/a.txt", "inside");
            _deeper = await PutAsync("/holiday/day 1/b.txt", "deeper");
            _underEncrypted = await PutAsync("/holiday/secret/c.txt", "plain under an encrypted folder");
            await EncryptFolderAsync("/holiday/secret");
            _encrypted = await PutEncryptedAsync("/holiday/locked.txt");
            _outside = await PutAsync("/outside.txt", "outside");
        }

        public async Task DisposeAsync()
        {
            await _host.DisposeAsync();
            Directory.Delete(_webRoot, recursive: true);
        }

        [Fact]
        public async Task CreateLink_Folder_OpensAsAPageAndIsListedAsOne()
        {
            ShareLink link = await ShareAsync("/holiday");

            ShelfLink listed = Assert.Single((await _host.AdminClient.GetFromJsonAsync<IReadOnlyList<ShelfLink>>("/api/shelves/docs/links"))!);
            DirectoryListing folder = (await _host.AdminClient.GetFromJsonAsync<DirectoryListing>("/api/shelves/docs/entries?path=/holiday"))!;

            Assert.Equal((SharedEntryKind.Folder, ShareOpens.Page), (link.Entry, link.Opens));
            ShareLinkListing share = Assert.IsType<ShareLinkListing>(listed);
            Assert.Equal((SharedEntryKind.Folder, ShareOpens.Page, "/holiday", folder.Directory.Id), (share.Entry, share.Opens, share.Path, share.EntryId));
        }

        [Fact]
        public async Task CreateLink_RootAndNestedFolders_AreListedByTheirPaths()
        {
            await ShareAsync("/");
            await ShareAsync("/holiday/day 1");

            IReadOnlyList<ShelfLink> listed = (await _host.AdminClient.GetFromJsonAsync<IReadOnlyList<ShelfLink>>("/api/shelves/docs/links"))!;

            Assert.Equal(new[] { "/", "/holiday/day 1" }, listed.Cast<ShareLinkListing>().Select(link => link.Path).Order(StringComparer.Ordinal));
        }

        [Fact]
        public async Task CreateLink_FileWithoutOpens_OpensAsTheFile()
        {
            ShareLink link = await ShareAsync("/outside.txt");

            Assert.Equal((SharedEntryKind.File, ShareOpens.File), (link.Entry, link.Opens));
        }

        [Fact]
        public async Task CreateLink_IsAShortCodeOfLettersAndDigits()
        {
            ShareLink link = await ShareAsync("/holiday");

            Assert.Matches($"^/s/[0-9A-Za-z]{{{LinkCodes.Length}}}$", link.Url);
        }

        [Fact]
        public async Task CreateLink_FolderAskedToOpenAsTheFile_Returns400()
        {
            HttpResponseMessage response = await _host.AdminClient.PostAsync("/api/shelves/docs/share-link?path=/holiday&opens=file", null);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Theory]
        [InlineData("/holiday/secret")]
        [InlineData("/holiday/locked.txt")]
        [InlineData("/holiday/secret/c.txt")]
        public async Task CreateLink_EncryptedFolderOrFileOrAPlainFileInsideAnEncryptedFolder_Returns409(string path)
        {
            HttpResponseMessage response = await _host.AdminClient.PostAsync($"/api/shelves/docs/share-link?path={Uri.EscapeDataString(path)}&opens=page", null);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }

        [Fact]
        public async Task CreateLink_KeepsOnlyTheCodesHash()
        {
            ShareLink link = await ShareAsync("/holiday");

            await StoredLinkCodes.AssertOnlyTheHashOfAsync(_host.TestRoot.SessionFactory, CodeOf(link));
        }

        [Fact]
        public async Task Open_PageLink_AnswersTheWebUi()
        {
            ShareLink link = await ShareAsync("/holiday");

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync(link.Url);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(IndexHtml, await response.Content.ReadAsStringAsync());
            Assert.True(response.Headers.CacheControl?.NoStore, "Cache-Control has no-store");
            Assert.True(response.Headers.CacheControl?.NoCache, "Cache-Control has no-cache");
        }

        [Fact]
        public async Task Open_PageLinkOnAServerWithNoWebUi_IsNotFoundSayingSo()
        {
            await using ServerTestHost host = await ServerTestHost.StartAsync();
            await host.CreateShelfAsync("docs");
            await host.PutAsAdminAsync("docs", "/holiday/a.txt", "inside"u8.ToArray(), "text/plain");
            ShareLink link = await host.ShareAsAdminAsync("docs", "/holiday");

            HttpResponseMessage response = await host.AnonymousClient.GetAsync(link.Url);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(ShareLinkController.NoPage, (await response.Content.ReadFromJsonAsync<ErrorResponse>())?.Message);
        }

        [Fact]
        public async Task Open_NoSuchCodeByABrowser_AnswersTheWebUiAs404()
        {
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, $"/s/{ServerTestHost.NoSuchShareCode}") { Headers = { Accept = { new MediaTypeWithQualityHeaderValue("text/html") } } };

            HttpResponseMessage response = await _host.AnonymousClient.SendAsync(request);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(IndexHtml, await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task Open_NoSuchCodeByAProgram_IsAnError()
        {
            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/s/{ServerTestHost.NoSuchShareCode}");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(ErrorCodes.NotFound, (await response.Content.ReadFromJsonAsync<ErrorResponse>())?.Code);
        }

        [Fact]
        public async Task Shares_FileLink_ReadsNoneOfThePagesReads()
        {
            string code = CodeOf(await ShareAsync("/outside.txt", "file"));

            HttpResponseMessage share = await _host.AnonymousClient.GetAsync($"/api/shares/{code}");
            HttpResponseMessage content = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content");

            Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (share.StatusCode, content.StatusCode));
        }

        [Fact]
        public async Task Shares_FilePage_DescribesTheFileByItsNameAlone()
        {
            string code = CodeOf(await ShareAsync("/holiday/day 1/b.txt", "page"));

            string json = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}");
            Share share = JsonSerializer.Deserialize<Share>(json, JsonSerializerOptions.Web)!;

            Assert.Equal((SharedEntryKind.File, "b.txt", "/b.txt", _deeper.Id, (long)"deeper".Length), (share.Entry, share.Name, share.File!.Path, share.File.Id, share.File.SizeBytes));
            AssertNamesNoShelf(json);
            AssertNamesNoPathFromTheRoot(json);
        }

        [Fact]
        public async Task Shares_FilePage_ServesTheFileAndSavesItUnderItsName()
        {
            string code = CodeOf(await ShareAsync("/holiday/a.txt", "page"));

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?download=true");

            Assert.Equal("inside", await response.Content.ReadAsStringAsync());
            Assert.Equal("a.txt", response.Content.Headers.ContentDisposition?.FileName);
            Assert.StartsWith("sandbox", Assert.Single(response.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Shares_FilePageByItsOwnIdOrPath_IsServed(bool byId)
        {
            string code = CodeOf(await ShareAsync("/holiday/a.txt", "page"));
            string query = byId ? $"id={_inside.Id}" : "path=/a.txt";

            string contents = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/content?{query}");

            Assert.Equal("inside", contents);
        }

        [Fact]
        public async Task Shares_FilePageByAnotherFilesId_IsNotFound()
        {
            string code = CodeOf(await ShareAsync("/holiday/a.txt", "page"));

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?id={_outside.Id}");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        public async Task Shares_FilePageEntries_IsNotFound()
        {
            string code = CodeOf(await ShareAsync("/holiday/a.txt", "page"));

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/entries");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        public async Task Shares_FolderListing_HoldsItsFoldersAndFilesButNothingEncrypted()
        {
            string code = CodeOf(await ShareAsync("/holiday"));

            string json = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/entries");
            SharedFolderListing listing = JsonSerializer.Deserialize<SharedFolderListing>(json, JsonSerializerOptions.Web)!;

            Assert.Equal(("holiday", "/"), (listing.Name, listing.Path));
            Assert.Equal(new[] { ("day 1", "/day 1", 1) }, listing.Folders.Select(folder => (folder.Name, folder.Path, folder.ItemCount)));
            Assert.Equal(new[] { ("a.txt", "/a.txt") }, listing.Files.Select(file => (file.Name, file.Path)));
            Assert.DoesNotContain("secret", json, StringComparison.Ordinal);
            Assert.DoesNotContain("locked", json, StringComparison.Ordinal);
            AssertNamesNoShelf(json);
            AssertNamesNoPathFromTheRoot(json);
        }

        [Fact]
        public async Task Shares_FolderListing_CountsNoEncryptedItem()
        {
            await PutEncryptedAsync("/holiday/day 1/hidden.txt");
            await PutAsync("/holiday/day 1/vault/d.txt", "d");
            await EncryptFolderAsync("/holiday/day 1/vault");
            string code = CodeOf(await ShareAsync("/holiday"));

            SharedFolderListing listing = (await _host.AnonymousClient.GetFromJsonAsync<SharedFolderListing>($"/api/shares/{code}/entries"))!;

            Assert.Equal(1, Assert.Single(listing.Folders).ItemCount);
        }

        [Fact]
        public async Task Shares_FolderListingBelow_IsByPathFromTheSharedFolder()
        {
            string code = CodeOf(await ShareAsync("/holiday"));

            SharedFolderListing listing = (await _host.AnonymousClient.GetFromJsonAsync<SharedFolderListing>($"/api/shares/{code}/entries?path={Uri.EscapeDataString("/day 1")}"))!;

            Assert.Equal(("day 1", "/day 1"), (listing.Name, listing.Path));
            Assert.Equal(new[] { ("b.txt", "/day 1/b.txt") }, listing.Files.Select(file => (file.Name, file.Path)));
        }

        [Fact]
        public async Task Shares_FolderContent_ByPathOrIdBelowIt_IsServed()
        {
            string code = CodeOf(await ShareAsync("/holiday"));

            string byPath = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/content?path={Uri.EscapeDataString("/day 1/b.txt")}");
            string byId = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/content?id={_deeper.Id}");

            Assert.Equal(("deeper", "deeper"), (byPath, byId));
        }

        [Theory]
        [InlineData("path=/secret/c.txt")]
        [InlineData("path=/locked.txt")]
        [InlineData("path=/outside.txt")]
        [InlineData("path=/holiday/a.txt")]
        [InlineData("path=/")]
        [InlineData("path=/day 1")]
        public async Task Shares_FolderContent_ByAPathItDoesNotReach_IsNotFound(string query)
        {
            string code = CodeOf(await ShareAsync("/holiday"));

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?{query}");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Theory]
        [InlineData("path=/../outside.txt")]
        [InlineData("path=/day 1/../../outside.txt")]
        [InlineData("path=/./a.txt")]
        public async Task Shares_FolderContent_PathThatClimbs_IsRefused(string query)
        {
            string code = CodeOf(await ShareAsync("/holiday"));

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?{query}");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Shares_FolderContent_ByBothPathAndIdOrByNeither_IsRefused(bool both)
        {
            string code = CodeOf(await ShareAsync("/holiday"));
            string query = both ? $"?path=/a.txt&id={_inside.Id}" : string.Empty;

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content{query}");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task Shares_FolderContent_ByTheIdOfAFileItDoesNotReach_IsNotFound()
        {
            await _host.CreateShelfAsync("other");
            ShelfFile elsewhere = await _host.PutAsAdminAsync("other", "/holiday/a.txt", "other shelf"u8.ToArray(), "text/plain");
            ShelfFile trashed = await PutAsync("/holiday/gone.txt", "trashed");
            (await _host.AdminClient.DeleteAsync("/api/shelves/docs/files?path=/holiday/gone.txt")).EnsureSuccessStatusCode();
            string code = CodeOf(await ShareAsync("/holiday"));
            Dictionary<string, Guid> ids = new Dictionary<string, Guid>
            {
                ["outside"] = _outside.Id,
                ["in the trash"] = trashed.Id,
                ["under an encrypted folder"] = _underEncrypted.Id,
                ["encrypted"] = _encrypted.Id,
                ["on another shelf"] = elsewhere.Id,
                ["of no file"] = Guid.NewGuid(),
            };

            Dictionary<string, HttpStatusCode> statuses = new Dictionary<string, HttpStatusCode>();
            foreach ((string name, Guid id) in ids)
            {
                statuses[name] = (await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?id={id}")).StatusCode;
            }

            Assert.Equal(ids.Keys.ToDictionary(name => name, _ => HttpStatusCode.NotFound), statuses);
        }

        [Fact]
        public async Task Shares_FolderOfASiblingWithItsNameAsAPrefix_IsNotReached()
        {
            ShelfFile sibling = await PutAsync("/holiday 2/z.txt", "sibling");
            string code = CodeOf(await ShareAsync("/holiday"));

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?id={sibling.Id}");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        public async Task Shares_FolderListingOfAnEncryptedFolderBelow_IsNotFound()
        {
            string code = CodeOf(await ShareAsync("/holiday"));

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/entries?path=/secret");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        public async Task Shares_FolderListingOfAFolderBelowInTheTrash_IsNotFound()
        {
            await PutAsync("/holiday/old/x.txt", "x");
            (await _host.AdminClient.DeleteAsync("/api/shelves/docs/directories?path=/holiday/old")).EnsureSuccessStatusCode();
            string code = CodeOf(await ShareAsync("/holiday"));

            HttpResponseMessage listing = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/entries?path=/old");
            HttpResponseMessage content = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?path=/old/x.txt");

            Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (listing.StatusCode, content.StatusCode));
        }

        [Fact]
        public async Task Shares_FileMovedOutOfTheFolder_IsNoLongerReachedAndOneMovedInIs()
        {
            string code = CodeOf(await ShareAsync("/holiday"));
            (await _host.AdminClient.PostAsJsonAsync($"/api/shelves/docs/files/move?id={_inside.Id}", new MoveRequest { ToPath = "/away/a.txt" })).EnsureSuccessStatusCode();
            (await _host.AdminClient.PostAsJsonAsync($"/api/shelves/docs/files/move?id={_outside.Id}", new MoveRequest { ToPath = "/holiday/came.txt" })).EnsureSuccessStatusCode();

            HttpResponseMessage movedOut = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?id={_inside.Id}");
            string movedIn = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/content?path=/came.txt");

            Assert.Equal(HttpStatusCode.NotFound, movedOut.StatusCode);
            Assert.Equal("outside", movedIn);
        }

        [Fact]
        public async Task Shares_FolderInTheTrash_IsNotFoundUntilRestored()
        {
            string code = CodeOf(await ShareAsync("/holiday"));
            HttpResponseMessage deleted = await _host.AdminClient.DeleteAsync("/api/shelves/docs/directories?path=/holiday");
            TrashEntry entry = (await deleted.Content.ReadFromJsonAsync<TrashEntry>())!;

            HttpResponseMessage trashed = await _host.AnonymousClient.GetAsync($"/api/shares/{code}");
            HttpResponseMessage trashedContent = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?id={_inside.Id}");
            (await _host.AdminClient.PostAsync($"/api/shelves/docs/trash/{entry.DeletionId}/restore", null)).EnsureSuccessStatusCode();
            HttpResponseMessage restored = await _host.AnonymousClient.GetAsync($"/api/shares/{code}");

            Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.OK), (trashed.StatusCode, trashedContent.StatusCode, restored.StatusCode));
        }

        [Fact]
        public async Task Shares_FolderEncryptedSince_Returns409()
        {
            string code = CodeOf(await ShareAsync("/holiday/day 1"));
            await EncryptFolderAsync("/holiday/day 1");

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?path=/b.txt");

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            await AssertRefusalNamesNothingAsync(response);
        }

        [Fact]
        public async Task Shares_FolderInsideAFolderEncryptedSince_Returns409()
        {
            await PutAsync("/trip/day/x.txt", "x");
            string code = CodeOf(await ShareAsync("/trip/day"));
            await EncryptFolderAsync("/trip");

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}");

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            await AssertRefusalNamesNothingAsync(response, "/trip");
        }

        [Fact]
        public async Task Shares_FileWhoseFolderWasEncryptedSince_Returns409()
        {
            ShelfFile plain = await PutAsync("/trip/x.txt", "x");
            string code = CodeOf(await ShareAsync("/trip/x.txt", "page"));
            await EncryptFolderAsync("/trip");

            HttpResponseMessage page = await _host.AnonymousClient.GetAsync($"/api/shares/{code}");
            HttpResponseMessage content = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/content?id={plain.Id}");

            Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (page.StatusCode, content.StatusCode));
            await AssertRefusalNamesNothingAsync(content, "/trip");
        }

        [Fact]
        public async Task Shares_Revoked_IsNotFound()
        {
            ShareLink link = await ShareAsync("/holiday");
            (await _host.AdminClient.DeleteAsync($"/api/shelves/docs/links/{link.Id}")).EnsureSuccessStatusCode();

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{CodeOf(link)}/entries");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        public async Task Shares_MakerNoLongerReadsTheShelf_IsNotFound()
        {
            (await _host.AdminClient.PutAsJsonAsync($"/api/shelves/docs/access/{_host.MemberId}", new SetShelfAccessRequest { Permission = ShelfAccessPermission.Read })).EnsureSuccessStatusCode();
            HttpResponseMessage made = await _host.MemberClient.PostAsync("/api/shelves/docs/share-link?path=/holiday", null);
            string code = CodeOf((await made.Content.ReadFromJsonAsync<ShareLink>())!);
            (await _host.AdminClient.DeleteAsync($"/api/shelves/docs/access/{_host.MemberId}")).EnsureSuccessStatusCode();

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            await AssertRefusalNamesNothingAsync(response);
        }

        [Fact]
        public async Task Shares_SharedRoot_IsNamedSharedFolderNotTheShelfAndPathsFromIt()
        {
            string code = CodeOf(await ShareAsync("/"));

            string json = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}");
            string listingJson = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/entries");
            SharedFolderListing listing = JsonSerializer.Deserialize<SharedFolderListing>(listingJson, JsonSerializerOptions.Web)!;

            Assert.Equal("Shared folder", JsonSerializer.Deserialize<Share>(json, JsonSerializerOptions.Web)!.Name);
            Assert.Equal("Shared folder", listing.Name);
            Assert.Equal(new[] { "/outside.txt" }, listing.Files.Select(file => file.Path));
            AssertNamesNoShelf(json);
            AssertNamesNoShelf(listingJson);
        }

        /// <summary>That <paramref name="json"/> names the shelf neither by its name nor by its id.</summary>
        private void AssertNamesNoShelf(string json)
        {
            Assert.DoesNotContain("docs", json, StringComparison.Ordinal);
            Assert.DoesNotContain(_shelf.Id.ToString("D"), json, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// That a refusal answered through a link names neither the shelf nor what the link shares by its path
        /// from the shelf's root, <paramref name="shared"/>.
        /// </summary>
        private async Task AssertRefusalNamesNothingAsync(HttpResponseMessage response, string shared = "/holiday")
        {
            string json = await response.Content.ReadAsStringAsync();
            Assert.NotEmpty(json);
            AssertNamesNoShelf(json);
            Assert.DoesNotContain(shared, json, StringComparison.Ordinal);
        }

        /// <summary>That <paramref name="json"/>, answered through a link to what is under <c>/holiday</c>, names no path from the shelf's root.</summary>
        private static void AssertNamesNoPathFromTheRoot(string json)
        {
            Assert.DoesNotContain("/holiday", json, StringComparison.Ordinal);
        }

        private Task<ShareLink> ShareAsync(string path, string? opens = null)
        {
            return _host.ShareAsAdminAsync("docs", path, opens);
        }

        private static string CodeOf(ShareLink link)
        {
            return ServerTestHost.SecretOf(link.Url);
        }

        private Task<ShelfFile> PutAsync(string path, string text)
        {
            return _host.PutAsAdminAsync("docs", path, Encoding.UTF8.GetBytes(text), "text/plain");
        }

        private async Task<ShelfFile> PutEncryptedAsync(string path)
        {
            using StringContent body = new StringContent("age-encryption.org/v1\nencrypted contents");
            HttpResponseMessage response = await _host.AdminClient.PutAsync($"/api/shelves/docs/content?path={Uri.EscapeDataString(path)}&encrypted=true", body);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ShelfFile>())!;
        }

        private async Task EncryptFolderAsync(string path)
        {
            string check = await FolderPassword.CreateCheckAsync("pw", CancellationToken.None, workFactor: 10);
            (await _host.AdminClient.PutAsJsonAsync($"/api/shelves/docs/directories/encryption?path={Uri.EscapeDataString(path)}", new SetFolderEncryptionRequest { Check = check })).EnsureSuccessStatusCode();
        }
    }
}
