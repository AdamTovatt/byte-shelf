using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Storage.Repositories;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfCommon;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.Storage
{
    /// <summary>
    /// The used bytes each shelf keeps, which triggers change with every write to its file rows: after each kind of
    /// change, every shelf's equal the recount of its file rows, and the bytes the change leaves.
    /// </summary>
    public sealed class ShelfUsedBytesTests : ServiceTestBase
    {
        [Fact]
        public async Task Store_CountsTheFileOnItsOwnShelfAlone()
        {
            Shelf shelf = await CreateShelfAsync();
            Shelf other = await CreateShelfAsync("other");

            await StoreTextAsync(shelf, "/a.txt", "abc");

            await AssertUsedBytesAsync((shelf, "abc".Length), (other, 0));
        }

        [Fact]
        public async Task Overwrite_CountsTheFileItMovedToTheTrashToo()
        {
            Shelf shelf = await CreateShelfAsync();
            await StoreTextAsync(shelf, "/a.txt", "abc");

            await StoreTextAsync(shelf, "/a.txt", "hello", overwrite: true);

            await AssertUsedBytesAsync((shelf, "abc".Length + "hello".Length));
        }

        [Fact]
        public async Task Swap_CountsTheNewContentsInPlaceOfTheOld()
        {
            Shelf shelf = await CreateShelfAsync();
            ShelfFile file = await StoreTextAsync(shelf, "/a.txt", "plain words");

            await EncryptInPlaceAsync(shelf, file);

            await AssertUsedBytesAsync((shelf, AgeBytes.Length));
        }

        [Fact]
        public async Task TrashAndRestore_KeepTheFilesCounted()
        {
            Shelf shelf = await CreateShelfAsync();
            await StoreTextAsync(shelf, "/a.txt", "abc");
            await StoreTextAsync(shelf, "/d/b.txt", "de");

            TrashEntry file = await FileService.DeleteFileAsync(shelf, EntryReference.ForPath("/a.txt"));
            TrashEntry directory = await DirectoryService.DeleteAsync(shelf, EntryReference.ForPath("/d"));
            await AssertUsedBytesAsync((shelf, "abc".Length + "de".Length));

            await TrashService.RestoreAsync(shelf, file.DeletionId);
            await TrashService.RestoreAsync(shelf, directory.DeletionId);
            await AssertUsedBytesAsync((shelf, "abc".Length + "de".Length));
        }

        [Fact]
        public async Task PurgeOfTheTrashPastItsWindow_StopsCountingWhatItPurged()
        {
            Shelf shelf = await CreateShelfAsync();
            await StoreTextAsync(shelf, "/a.txt", "abc");
            await StoreTextAsync(shelf, "/b.txt", "de");
            await FileService.DeleteFileAsync(shelf, EntryReference.ForPath("/a.txt"));
            Clock.Advance(Options.RestoreWindow + TimeSpan.FromSeconds(1));

            Assert.Equal(1, await TrashService.PurgeExpiredAsync(CancellationToken.None));

            await AssertUsedBytesAsync((shelf, "de".Length));
        }

        [Fact]
        public async Task EmptyTheTrash_StopsCountingWhatItHeld()
        {
            Shelf shelf = await CreateShelfAsync();
            await StoreTextAsync(shelf, "/a.txt", "abc");
            await StoreTextAsync(shelf, "/d/b.txt", "de");
            await StoreTextAsync(shelf, "/c.txt", "f");
            await FileService.DeleteFileAsync(shelf, EntryReference.ForPath("/a.txt"));
            await DirectoryService.DeleteAsync(shelf, EntryReference.ForPath("/d"));

            Assert.Equal(2, await TrashService.EmptyAsync(shelf, CancellationToken.None));

            await AssertUsedBytesAsync((shelf, "f".Length));
        }

        [Fact]
        public async Task SameContentsOnTwoShelves_CountOnEveryRowThatHoldsThem()
        {
            Shelf shelf = await CreateShelfAsync();
            Shelf other = await CreateShelfAsync("other");
            await StoreTextAsync(shelf, "/a.txt", "abc");
            await StoreTextAsync(shelf, "/copy.txt", "abc");
            await StoreTextAsync(other, "/a.txt", "abc");
            await AssertUsedBytesAsync((shelf, 2 * "abc".Length), (other, "abc".Length));

            await FileService.DeleteFileAsync(shelf, EntryReference.ForPath("/copy.txt"));
            await TrashService.EmptyAsync(shelf, CancellationToken.None);

            await AssertUsedBytesAsync((shelf, "abc".Length), (other, "abc".Length));
        }

        [Fact]
        public async Task DeleteShelf_OnceEmptied_LeavesTheOthersCounted()
        {
            Shelf gone = await CreateShelfAsync("gone");
            Shelf other = await CreateShelfAsync("other");
            await StoreTextAsync(gone, "/a.txt", "abc");
            await StoreTextAsync(other, "/a.txt", "abc");
            await FileService.DeleteFileAsync(gone, EntryReference.ForPath("/a.txt"));
            await TrashService.EmptyAsync(gone, CancellationToken.None);

            await ShelfService.DeleteAsync(gone);

            await AssertUsedBytesAsync((other, "abc".Length));
        }

        /// <summary>
        /// Maintenance corrects a shelf by the difference a recount found, not to the recount, so what the triggers counted
        /// after it was read stays counted.
        /// </summary>
        [Fact]
        public async Task CorrectUsedBytes_ByTheDifferenceARecountFound_KeepsWhatWasCountedSince()
        {
            Shelf shelf = await CreateShelfAsync();
            await StoreTextAsync(shelf, "/a.txt", "abc");
            await TestShelfUsedBytes.SetUsedBytesAsync(Services, shelf, 1000);
            IShelfRepository shelves = Services.GetRequiredService<IShelfRepository>();
            UsedBytesRecount recount = (await shelves.RecountUsedBytesAsync()).Single(row => row.ShelfId == shelf.Id);

            await StoreTextAsync(shelf, "/b.txt", "de");
            await shelves.CorrectUsedBytesAsync(shelf.Id, recount.Difference);

            await AssertUsedBytesAsync((shelf, "abc".Length + "de".Length));
        }

        private Task AssertUsedBytesAsync(params (Shelf Shelf, long Bytes)[] expected)
        {
            return TestShelfUsedBytes.AssertUsedBytesAsync(Services, expected);
        }
    }
}
