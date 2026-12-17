using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfClient;
using ByteShelfCommon;

namespace ByteShelf.Server.Tests.Client
{
    /// <summary>Reactions to files, the same in both clients.</summary>
    public abstract partial class ClientContractTests
    {
        private const string ReaderPassword = "password-for-tests";

        [Fact]
        public async Task SetReactionsAsync_Give_CountsItAsTheCallers()
        {
            await UploadTextAsync("/a.txt", "a");

            ShelfFile reacted = await ReactAsync(Shelf, "/a.txt", FileReaction.Good, given: true);

            Assert.Equal(["good 1 mine"], TestReactions.CountsOf(reacted));
            Assert.Equal(["good 1 mine"], TestReactions.CountsOf(await Shelf.GetFileAsync("/a.txt")));
        }

        [Fact]
        public async Task SetReactionsAsync_GiveTwice_CountsItOnce()
        {
            await UploadTextAsync("/a.txt", "a");

            await ReactAsync(Shelf, "/a.txt", FileReaction.Love, given: true);
            ShelfFile again = await ReactAsync(Shelf, "/a.txt", FileReaction.Love, given: true);

            Assert.Equal(["love 1 mine"], TestReactions.CountsOf(again));
        }

        [Fact]
        public async Task SetReactionsAsync_TakeBack_RemovesOnlyThatKind()
        {
            await UploadTextAsync("/a.txt", "a");
            await ReactAsync(Shelf, "/a.txt", FileReaction.Love, given: true);
            await ReactAsync(Shelf, "/a.txt", FileReaction.Done, given: true);

            ShelfFile taken = await ReactAsync(Shelf, "/a.txt", FileReaction.Love, given: false);

            Assert.Equal(["done 1 mine"], TestReactions.CountsOf(taken));
        }

        [Fact]
        public async Task SetReactionsAsync_TakeBackNeverGiven_LeavesNone()
        {
            await UploadTextAsync("/a.txt", "a");

            ShelfFile taken = await ReactAsync(Shelf, "/a.txt", FileReaction.Bad, given: false);

            Assert.Null(taken.Reactions);
        }

        [Fact]
        public async Task SetReactionsAsync_TwoReactors_CountsEachMarkingOnlyTheReadersOwn()
        {
            await UploadTextAsync("/a.txt", "a");
            IShelfClient reader = await ReaderOfDocsAsync("reader@example.com");

            await ReactAsync(Shelf, "/a.txt", FileReaction.Funny, given: true);
            await ReactAsync(reader, "/a.txt", FileReaction.Funny, given: true);
            await ReactAsync(reader, "/a.txt", FileReaction.ToLookAt, given: true);

            Assert.Equal(["funny 2 mine", "toLookAt 1"], TestReactions.CountsOf(await Shelf.GetFileAsync("/a.txt")));
            Assert.Equal(["funny 2 mine", "toLookAt 1 mine"], TestReactions.CountsOf(await reader.GetFileAsync("/a.txt")));
        }

        [Fact]
        public async Task SetReactionsAsync_ReadersTakeBack_LeavesTheOthers()
        {
            await UploadTextAsync("/a.txt", "a");
            IShelfClient reader = await ReaderOfDocsAsync("reader@example.com");
            await ReactAsync(Shelf, "/a.txt", FileReaction.Good, given: true);
            await ReactAsync(reader, "/a.txt", FileReaction.Good, given: true);

            ShelfFile taken = await ReactAsync(reader, "/a.txt", FileReaction.Good, given: false);

            Assert.Equal(["good 1"], TestReactions.CountsOf(taken));
        }

        [Fact]
        public async Task SetReactionsAsync_SeveralFiles_RefusesOnlyTheMissingOne()
        {
            await UploadTextAsync("/a.txt", "a");
            await UploadTextAsync("/b.txt", "b");

            IReadOnlyList<ReactionResult> results = await Shelf.SetReactionsAsync(
                SetReactionsRequest.ForPaths(["/a.txt", "/missing.txt", "/b.txt"], FileReaction.Done, given: true));

            Assert.Equal(new[] { null, ErrorCodes.NotFound, null }, results.Select(result => result.Error?.Code));
            Assert.Equal(["done 1 mine"], TestReactions.CountsOf(await Shelf.GetFileAsync("/b.txt")));
        }

        [Fact]
        public async Task SetReactionsAsync_EachItemItsOwnChange_AppliesThemInOrder()
        {
            await UploadTextAsync("/a.txt", "a");

            IReadOnlyList<ReactionResult> results = await Shelf.SetReactionsAsync(new SetReactionsRequest
            {
                Reactions =
                [
                    new ReactionChange { Path = "/a.txt", Reaction = FileReaction.Love, Given = true },
                    new ReactionChange { Path = "/a.txt", Reaction = FileReaction.Good, Given = true },
                    new ReactionChange { Path = "/a.txt", Reaction = FileReaction.Love, Given = false },
                ],
            });

            Assert.Equal(
                [["love 1 mine"], ["love 1 mine", "good 1 mine"], ["good 1 mine"]],
                results.Select(result => TestReactions.CountsOf(result.File!).ToList()));
        }

        [Fact]
        public async Task SetReactionsAsync_Directory_RefusesIt()
        {
            await Shelf.CreateDirectoryAsync("/folder");

            IReadOnlyList<ReactionResult> results = await Shelf.SetReactionsAsync(SetReactionsRequest.ForPaths(["/folder"], FileReaction.Good, given: true));

            Assert.Equal(ErrorCodes.NotFound, Assert.Single(results).Error?.Code);
        }

        [Fact]
        public async Task SetReactionsAsync_FileInTheTrash_RefusesIt()
        {
            await UploadTextAsync("/a.txt", "a");
            await Shelf.DeleteFileAsync("/a.txt");

            IReadOnlyList<ReactionResult> results = await Shelf.SetReactionsAsync(SetReactionsRequest.ForPaths(["/a.txt"], FileReaction.Good, given: true));

            Assert.Equal(ErrorCodes.NotFound, Assert.Single(results).Error?.Code);
        }

        [Fact]
        public async Task SetReactionsAsync_Reacting_LeavesTheFilesUpdatedAt()
        {
            ShelfFile stored = await UploadTextAsync("/a.txt", "a");

            ShelfFile reacted = await ReactAsync(Shelf, "/a.txt", FileReaction.Good, given: true);

            Assert.Equal(stored.UpdatedAt, reacted.UpdatedAt);
        }

        [Fact]
        public async Task ListAsync_FileWithReactions_ListsTheirCounts()
        {
            await UploadTextAsync("/a.txt", "a");
            await UploadTextAsync("/b.txt", "b");
            await ReactAsync(Shelf, "/a.txt", FileReaction.Love, given: true);

            DirectoryListing listing = await Shelf.ListAsync();

            Assert.Equal(["love 1 mine"], TestReactions.CountsOf(listing.Files.Single(file => file.Name == "a.txt")));
            Assert.Null(listing.Files.Single(file => file.Name == "b.txt").Reactions);
        }

        [Fact]
        public async Task SearchAsync_Reaction_FindsTheFilesAnyoneGaveIt()
        {
            await UploadTextAsync("/a.txt", "a");
            await UploadTextAsync("/b.txt", "b");
            await UploadTextAsync("/c.txt", "c");
            IShelfClient reader = await ReaderOfDocsAsync("reader@example.com");
            await ReactAsync(Shelf, "/a.txt", FileReaction.ToLookAt, given: true);
            await ReactAsync(reader, "/b.txt", FileReaction.ToLookAt, given: true);
            await ReactAsync(reader, "/c.txt", FileReaction.Done, given: true);

            FileSearchResults found = await Shelf.SearchAsync(new FileSearch { Reaction = FileReaction.ToLookAt });

            Assert.Equal(["/a.txt", "/b.txt"], found.Files.Select(file => file.Path).Order(StringComparer.Ordinal));
        }

        [Fact]
        public async Task SearchAsync_MyReaction_FindsOnlyTheFilesTheCallerGaveIt()
        {
            await UploadTextAsync("/a.txt", "a");
            await UploadTextAsync("/b.txt", "b");
            IShelfClient reader = await ReaderOfDocsAsync("reader@example.com");
            await ReactAsync(Shelf, "/a.txt", FileReaction.ToLookAt, given: true);
            await ReactAsync(reader, "/b.txt", FileReaction.ToLookAt, given: true);

            FileSearchResults mine = await Shelf.SearchAsync(new FileSearch { MyReaction = FileReaction.ToLookAt });
            FileSearchResults readers = await reader.SearchAsync(new FileSearch { MyReaction = FileReaction.ToLookAt });

            Assert.Equal("/a.txt", Assert.Single(mine.Files).Path);
            Assert.Equal("/b.txt", Assert.Single(readers.Files).Path);
        }

        [Fact]
        public async Task UploadAsync_Overwrite_KeepsTheReactions()
        {
            await UploadTextAsync("/a.txt", "a");
            await ReactAsync(Shelf, "/a.txt", FileReaction.Good, given: true);

            await UploadTextAsync("/a.txt", "newer", overwrite: true);

            Assert.Equal(["good 1 mine"], TestReactions.CountsOf(await Shelf.GetFileAsync("/a.txt")));
        }

        [Fact]
        public async Task MoveFileAsync_FileWithReactions_KeepsThem()
        {
            await UploadTextAsync("/a.txt", "a");
            await ReactAsync(Shelf, "/a.txt", FileReaction.Good, given: true);

            await Shelf.MoveFileAsync("/a.txt", "/moved/b.txt");

            Assert.Equal(["good 1 mine"], TestReactions.CountsOf(await Shelf.GetFileAsync("/moved/b.txt")));
        }

        [Fact]
        public async Task SwapContentAsync_FileWithReactions_KeepsThem()
        {
            ShelfFile plain = await UploadTextAsync("/a.txt", "a");
            await ReactAsync(Shelf, "/a.txt", FileReaction.Done, given: true);

            await Shelf.SwapContentAsync(plain, await EncryptedAsync("a"), encrypted: true);

            Assert.Equal(["done 1 mine"], TestReactions.CountsOf(await Shelf.GetFileAsync("/a.txt")));
        }

        [Fact]
        public async Task DeleteFileAsync_ThenRestore_KeepsTheReactions()
        {
            await UploadTextAsync("/a.txt", "a");
            await ReactAsync(Shelf, "/a.txt", FileReaction.Love, given: true);
            TrashEntry deleted = await Shelf.DeleteFileAsync("/a.txt");

            await Shelf.RestoreAsync(deleted.DeletionId);

            Assert.Equal(["love 1 mine"], TestReactions.CountsOf(await Shelf.GetFileAsync("/a.txt")));
        }

        [Fact]
        public async Task GetReactionsAsync_FileWithReactions_NamesWhoGaveEach()
        {
            await UploadTextAsync("/a.txt", "a");
            IShelfClient reader = await ReaderOfDocsAsync("reader@example.com");
            await ReactAsync(Shelf, "/a.txt", FileReaction.Done, given: true);
            await ReactAsync(reader, "/a.txt", FileReaction.Love, given: true);

            IReadOnlyList<GivenReaction> given = await reader.GetReactionsAsync("/a.txt");

            Assert.Equal(
                [(FileReaction.Love, ReactorKind.User, "Reader", true), (FileReaction.Done, ReactorKind.User, "Admin", false)],
                given.Select(reaction => (reaction.Reaction, reaction.ReactorKind, reaction.ReactorName, reaction.Mine)));
        }

        [Fact]
        public async Task DeleteUserAsync_UserWhoReacted_TakesTheirReactionsAway()
        {
            await UploadTextAsync("/a.txt", "a");
            UserInfo user = await CreateReaderOfDocsAsync("reader@example.com");
            IShelfClient reader = (await SignInAsAsync(user, ReaderPassword)).Shelf("docs");
            await ReactAsync(Shelf, "/a.txt", FileReaction.Good, given: true);
            await ReactAsync(reader, "/a.txt", FileReaction.Good, given: true);

            await Client.DeleteUserAsync(user.Id);

            Assert.Equal(["good 1 mine"], TestReactions.CountsOf(await Shelf.GetFileAsync("/a.txt")));
        }

        [Fact]
        public async Task RemoveGrantAsync_UserWhoReacted_KeepsTheReactionsGiven()
        {
            await UploadTextAsync("/a.txt", "a");
            UserInfo user = await CreateReaderOfDocsAsync("reader@example.com");
            await ReactAsync((await SignInAsAsync(user, ReaderPassword)).Shelf("docs"), "/a.txt", FileReaction.Good, given: true);

            await Shelf.RemoveGrantAsync(user.Id);

            Assert.Equal(["good 1"], TestReactions.CountsOf(await Shelf.GetFileAsync("/a.txt")));
        }

        private async Task<IShelfClient> ReaderOfDocsAsync(string email)
        {
            UserInfo user = await CreateReaderOfDocsAsync(email);
            return (await SignInAsAsync(user, ReaderPassword)).Shelf("docs");
        }

        /// <summary>A user named "Reader" who may only read docs.</summary>
        private async Task<UserInfo> CreateReaderOfDocsAsync(string email)
        {
            UserInfo user = await Client.CreateUserAsync(new CreateUserRequest { Email = email, DisplayName = "Reader", Password = ReaderPassword });
            await Shelf.SetGrantAsync(user.Id, ShelfAccessPermission.Read);
            return user;
        }

        private static async Task<ShelfFile> ReactAsync(IShelfClient shelf, string path, FileReaction reaction, bool given)
        {
            ReactionResult result = Assert.Single(await shelf.SetReactionsAsync(SetReactionsRequest.ForPaths([path], reaction, given)));
            Assert.Null(result.Error);
            return result.File!;
        }
    }
}
