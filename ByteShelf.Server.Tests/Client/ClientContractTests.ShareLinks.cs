using ByteShelfClient;
using ByteShelfCommon;

namespace ByteShelf.Server.Tests.Client
{
    /// <summary>Links to share a file, the same in both clients.</summary>
    public abstract partial class ClientContractTests
    {
        [Fact]
        public async Task CreateShareLinkAsync_NoLifetime_IsAnAbsoluteLinkForADay()
        {
            await UploadTextAsync("/a.txt", "a");
            DateTimeOffset before = DateTimeOffset.UtcNow;

            ShareLink link = await Shelf.CreateShareLinkAsync("/a.txt");

            // A scheme, not just absolute: on Unix a path such as /api/x parses as an absolute file URI.
            Assert.Matches("^https?://", link.Url);
            Assert.InRange(link.ExpiresAt, before + ShareLink.Lifetime.Default, DateTimeOffset.UtcNow + ShareLink.Lifetime.Default);
        }

        [Fact]
        public async Task CreateShareLinkAsync_Lifetime_RunsOutThen()
        {
            await UploadTextAsync("/a.txt", "a");
            DateTimeOffset before = DateTimeOffset.UtcNow;

            ShareLink link = await Shelf.CreateShareLinkAsync("/a.txt", lifetime: TimeSpan.FromMinutes(90));

            Assert.InRange(link.ExpiresAt, before.AddMinutes(90), DateTimeOffset.UtcNow.AddMinutes(90));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(30)]
        [InlineData(5430)]
        [InlineData((7 * 24 * 3600) + 60)]
        public async Task CreateShareLinkAsync_LifetimeNotAllowed_ThrowsArgumentException(long seconds)
        {
            await UploadTextAsync("/a.txt", "a");

            await Assert.ThrowsAsync<ArgumentException>(() => Shelf.CreateShareLinkAsync("/a.txt", lifetime: TimeSpan.FromSeconds(seconds)));
        }

        [Fact]
        public async Task CreateShareLinkAsync_FileInTheTrash_ThrowsNotFound()
        {
            await UploadTextAsync("/a.txt", "a");
            await Shelf.DeleteFileAsync("/a.txt");

            ByteShelfException exception = await RefusalOf(Shelf.CreateShareLinkAsync("/a.txt"));

            Assert.Equal(ErrorCodes.NotFound, exception.Code);
        }

        [Fact]
        public async Task CreateShareLinkAsync_FileWithoutOpens_OpensAsTheFileAndAsAPageWhenAsked()
        {
            await UploadTextAsync("/a.txt", "a");

            ShareLink file = await Shelf.CreateShareLinkAsync("/a.txt");
            ShareLink page = await Shelf.CreateShareLinkAsync("/a.txt", ShareOpens.Page);

            Assert.Equal((SharedEntryKind.File, ShareOpens.File, SharedEntryKind.File, ShareOpens.Page), (file.Entry, file.Opens, page.Entry, page.Opens));
        }

        [Fact]
        public async Task CreateShareLinkAsync_Folder_OpensAsAPageAndIsListedAsOne()
        {
            await UploadTextAsync("/photos/a.txt", "a");

            ShareLink link = await Shelf.CreateShareLinkAsync("/photos");
            ShelfLink listed = Assert.Single(await Shelf.GetLinksAsync());

            Assert.Equal((SharedEntryKind.Folder, ShareOpens.Page), (link.Entry, link.Opens));
            Assert.Equal(
                (link.Id, ShelfLinkKind.Share, (SharedEntryKind?)SharedEntryKind.Folder, (ShareOpens?)ShareOpens.Page, "/photos", (Guid?)null),
                (listed.Id, listed.Kind, listed.Entry, listed.Opens, listed.Path, listed.FileId));
            Assert.Equal((await Shelf.ListAsync("/photos")).Directory.Id, listed.DirectoryId);
        }

        [Fact]
        public async Task CreateShareLinkAsync_FolderAskedToOpenAsTheFile_IsAnInvalidRequest()
        {
            await UploadTextAsync("/photos/a.txt", "a");

            ByteShelfException exception = await RefusalOf(Shelf.CreateShareLinkAsync("/photos", ShareOpens.File));

            Assert.Equal(ErrorCodes.InvalidRequest, exception.Code);
        }

        [Fact]
        public async Task GetLinksAsync_SharedFolderInTheTrash_HasNoPath()
        {
            await UploadTextAsync("/photos/a.txt", "a");
            await Shelf.CreateShareLinkAsync("/photos");
            await Shelf.DeleteDirectoryAsync("/photos");

            ShelfLink listed = Assert.Single(await Shelf.GetLinksAsync());

            Assert.Null(listed.Path);
        }
    }
}
