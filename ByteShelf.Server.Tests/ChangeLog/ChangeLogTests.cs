using ByteShelf.Server.Access.Models;
using ByteShelf.Server.ChangeLog.Models;
using ByteShelf.Server.ChangeLog.Repositories;
using ByteShelf.Server.Metadata.Models;
using ByteShelf.Server.Metadata.Repositories;
using ByteShelf.Server.Reactions.Models;
using ByteShelf.Server.Reactions.Repositories;
using ByteShelf.Server.Shared.Auth;
using ByteShelf.Server.Shared.Errors;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Storage.Services;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelf.Server.Users.Models;
using ByteShelf.Server.Users.Repositories;
using ByteShelf.Server.Users.Services;
using ByteShelfCommon;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.ChangeLog
{
    /// <summary>
    /// The change log records every change to storage, users and access, in commit order, with the
    /// entity's state afterwards.
    /// </summary>
    public class ChangeLogTests : ServiceTestBase
    {
        [Fact]
        public async Task StoreAsync_NewDirectory_LogsDirectoryThenFile()
        {
            Shelf shelf = await CreateShelfAsync();
            long before = await ChangeLog.GetLatestSequenceAsync();

            ShelfFile file = await StoreTextAsync(shelf, "/dir/a.txt", "a");

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(
                new[] { (ChangeEntityType.Directory, ChangeAction.Added), (ChangeEntityType.File, ChangeAction.Added) },
                entries.Select(entry => (entry.EntityType, entry.Action)));
            FileRecord logged = ChangePayload.Deserialize<FileRecord>(entries[1].Payload!);
            Assert.Equal(file.Id, logged.Id);
            Assert.Equal(file.Sha256, logged.Sha256);
        }

        [Fact]
        public async Task StoreAsync_Overwrite_LogsOldFileDeletedThenNewFileAdded()
        {
            Shelf shelf = await CreateShelfAsync();
            ShelfFile old = await StoreTextAsync(shelf, "/a.txt", "old");
            long before = await ChangeLog.GetLatestSequenceAsync();

            await StoreTextAsync(shelf, "/a.txt", "new", overwrite: true);

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(new[] { ChangeAction.Deleted, ChangeAction.Added }, entries.Select(entry => entry.Action));
            FileRecord deleted = ChangePayload.Deserialize<FileRecord>(entries[0].Payload!);
            Assert.Equal(old.Id, deleted.Id);
            Assert.NotNull(deleted.DeletedAt);
        }

        [Fact]
        public async Task PurgeExpiredAsync_LogsPurgeWithoutPayload()
        {
            Shelf shelf = await CreateShelfAsync();
            ShelfFile file = await StoreTextAsync(shelf, "/a.txt", "a");
            await FileService.DeleteFileAsync(shelf, EntryReference.ForId(file.Id));
            Clock.Advance(Options.RestoreWindow + TimeSpan.FromSeconds(1));
            long before = await ChangeLog.GetLatestSequenceAsync();

            await TrashService.PurgeExpiredAsync(CancellationToken.None);

            ChangeLogEntry entry = Assert.Single(await ChangeLog.GetAfterAsync(before, 100));
            Assert.Equal(ChangeAction.Purged, entry.Action);
            Assert.Equal(file.Id, entry.EntityId);
            Assert.Null(entry.Payload);
        }

        [Fact]
        public async Task StoreAsync_RefusedForConflict_LogsNothing()
        {
            Shelf shelf = await CreateShelfAsync();
            await StoreTextAsync(shelf, "/a.txt", "a");
            long before = await ChangeLog.GetLatestSequenceAsync();

            await Assert.ThrowsAsync<ConflictException>(() => StoreTextAsync(shelf, "/a.txt", "b"));

            Assert.Empty(await ChangeLog.GetAfterAsync(before, 100));
        }

        [Fact]
        public async Task RestoreAsync_LogsEachRestoredRowWithItsLiveState()
        {
            Shelf shelf = await CreateShelfAsync();
            ShelfFile file = await StoreTextAsync(shelf, "/a.txt", "a");
            TrashEntry deletion = await FileService.DeleteFileAsync(shelf, EntryReference.ForId(file.Id));
            long before = await ChangeLog.GetLatestSequenceAsync();

            await TrashService.RestoreAsync(shelf, deletion.DeletionId);

            ChangeLogEntry entry = Assert.Single(await ChangeLog.GetAfterAsync(before, 100));
            Assert.Equal(ChangeAction.Restored, entry.Action);
            FileRecord restored = ChangePayload.Deserialize<FileRecord>(entry.Payload!);
            Assert.Equal(file.Id, restored.Id);
            Assert.Null(restored.DeletedAt);
            Assert.Null(restored.DeletionId);
        }

        [Fact]
        public async Task MoveFileAsync_LogsTheFileMovedWithItsNewPlace()
        {
            Shelf shelf = await CreateShelfAsync();
            ShelfFile file = await StoreTextAsync(shelf, "/a.txt", "a");
            long before = await ChangeLog.GetLatestSequenceAsync();

            ShelfFile moved = await FileService.MoveFileAsync(shelf, EntryReference.ForId(file.Id), "/renamed.txt");

            ChangeLogEntry entry = Assert.Single(await ChangeLog.GetAfterAsync(before, 100));
            Assert.Equal((ChangeEntityType.File, ChangeAction.Moved), (entry.EntityType, entry.Action));
            Assert.Equal("renamed.txt", ChangePayload.Deserialize<FileRecord>(entry.Payload!).Name);
            Assert.Equal(moved.DirectoryId, ChangePayload.Deserialize<FileRecord>(entry.Payload!).DirectoryId);
        }

        [Fact]
        public async Task MoveDirectoryAsync_LogsOnlyTheDirectoryMovedWithItsNewPlace()
        {
            Shelf shelf = await CreateShelfAsync();
            await StoreTextAsync(shelf, "/drafts/a.txt", "a");
            ShelfDirectory archive = await DirectoryService.CreateAsync(shelf, "/archive");
            long before = await ChangeLog.GetLatestSequenceAsync();

            ShelfDirectory moved = await DirectoryService.MoveAsync(shelf, EntryReference.ForPath("/drafts"), "/archive/old");

            ChangeLogEntry entry = Assert.Single(await ChangeLog.GetAfterAsync(before, 100));
            Assert.Equal((ChangeEntityType.Directory, ChangeAction.Moved, moved.Id), (entry.EntityType, entry.Action, entry.EntityId));
            DirectoryRecord logged = ChangePayload.Deserialize<DirectoryRecord>(entry.Payload!);
            Assert.Equal(("old", archive.Id), (logged.Name, logged.ParentId));
        }

        [Fact]
        public async Task EntryBatches_LogEachItemDoneInOrderAndNothingForOneRefused()
        {
            Shelf shelf = await CreateShelfAsync();
            ShelfFile a = await StoreTextAsync(shelf, "/a.txt", "a");
            ShelfFile b = await StoreTextAsync(shelf, "/b.txt", "b");
            EntryBatches batches = Services.GetRequiredService<EntryBatches>();
            long before = await ChangeLog.GetLatestSequenceAsync();

            await batches.MoveAsync(
                shelf,
                new MoveEntriesRequest { Moves = new[] { new EntryMove { Path = "/b.txt", ToPath = "/c.txt" }, new EntryMove { Path = "/missing", ToPath = "/d" }, new EntryMove { Path = "/a.txt", ToPath = "/b.txt" } } },
                CancellationToken.None);
            await batches.SetDescriptionsAsync(shelf, new SetDescriptionsRequest { Paths = new[] { "/b.txt", "/c.txt" }, Description = "Signed" }, CancellationToken.None);

            Assert.Equal(
                new[] { (b.Id, ChangeAction.Moved), (a.Id, ChangeAction.Moved), (a.Id, ChangeAction.Updated), (b.Id, ChangeAction.Updated) },
                (await ChangeLog.GetAfterAsync(before, 100)).Select(entry => (entry.EntityId, entry.Action)));
        }

        [Fact]
        public async Task DeleteDirectoryAsync_LogsEveryDirectoryThenEveryFileDeleted()
        {
            Shelf shelf = await CreateShelfAsync();
            await StoreTextAsync(shelf, "/photos/2026/a.jpg", "a");
            long before = await ChangeLog.GetLatestSequenceAsync();

            await DirectoryService.DeleteAsync(shelf, EntryReference.ForPath("/photos"));

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(
                new[] { ChangeEntityType.Directory, ChangeEntityType.Directory, ChangeEntityType.File },
                entries.Select(entry => entry.EntityType));
            Assert.All(entries, entry => Assert.Equal(ChangeAction.Deleted, entry.Action));
        }

        [Fact]
        public async Task DeleteAsync_Shelf_LogsItsRootThenItselfGone()
        {
            Shelf shelf = await CreateShelfAsync();
            long before = await ChangeLog.GetLatestSequenceAsync();

            await ShelfService.DeleteAsync(shelf);

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(
                new[] { (ChangeEntityType.Directory, ChangeAction.Purged), (ChangeEntityType.Shelf, ChangeAction.Purged) },
                entries.Select(entry => (entry.EntityType, entry.Action)));
            Assert.All(entries, entry => Assert.Null(entry.Payload));
        }

        [Fact]
        public async Task UpdateAsync_Shelf_LogsItUpdatedWithItsNewSettings()
        {
            Shelf shelf = await CreateShelfAsync();
            long before = await ChangeLog.GetLatestSequenceAsync();

            await ShelfService.UpdateAsync(shelf, "renamed", 4096);

            ChangeLogEntry entry = Assert.Single(await ChangeLog.GetAfterAsync(before, 100));
            Assert.Equal((ChangeEntityType.Shelf, ChangeAction.Updated, shelf.Id), (entry.EntityType, entry.Action, entry.EntityId));
            Shelf logged = ChangePayload.Deserialize<Shelf>(entry.Payload!);
            Assert.Equal(("renamed", 4096L), (logged.Name, logged.QuotaBytes));
        }

        [Fact]
        public async Task UpdateAsync_ShelfDeletedMeanwhile_ThrowsNotFoundAndLogsNothing()
        {
            Shelf shelf = await CreateShelfAsync();
            await ShelfService.DeleteAsync(shelf);
            long before = await ChangeLog.GetLatestSequenceAsync();

            await Assert.ThrowsAsync<NotFoundException>(() => ShelfService.UpdateAsync(shelf, "renamed", null));

            Assert.Empty(await ChangeLog.GetAfterAsync(before, 100));
        }

        [Fact]
        public async Task EmptyAsync_LogsEveryTrashedRowPurged()
        {
            Shelf shelf = await CreateShelfAsync();
            await StoreTextAsync(shelf, "/photos/a.jpg", "a");
            await DirectoryService.DeleteAsync(shelf, EntryReference.ForPath("/photos"));
            long before = await ChangeLog.GetLatestSequenceAsync();

            await TrashService.EmptyAsync(shelf, CancellationToken.None);

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(
                new[] { (ChangeEntityType.File, ChangeAction.Purged), (ChangeEntityType.Directory, ChangeAction.Purged) },
                entries.Select(entry => (entry.EntityType, entry.Action)));
        }

        [Fact]
        public async Task CreateUserAsync_LogsTheUserThenTheirLoginWithItsPasswordHash()
        {
            long before = await ChangeLog.GetLatestSequenceAsync();

            User user = await CreateUserAsync("user@example.com");

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(
                new[] { (ChangeEntityType.User, ChangeAction.Added), (ChangeEntityType.UserLogin, ChangeAction.Added) },
                entries.Select(entry => (entry.EntityType, entry.Action)));
            Assert.Equal("user@example.com", ChangePayload.Deserialize<User>(entries[0].Payload!).Email);
            UserLogin login = ChangePayload.Deserialize<UserLogin>(entries[1].Payload!);
            Assert.Equal(user.Id, login.UserId);
            Assert.Equal(await StoredPasswordHashAsync("user@example.com"), login.Credential);
        }

        [Fact]
        public async Task UpdatePasswordAsync_LogsTheLoginWithTheNewHash()
        {
            User user = await CreateUserAsync("user@example.com");
            long before = await ChangeLog.GetLatestSequenceAsync();

            await Services.GetRequiredService<IUserService>().UpdatePasswordAsync(user.Id, "password-for-tests", "a-new-password");

            ChangeLogEntry entry = Assert.Single(await ChangeLog.GetAfterAsync(before, 100));
            Assert.Equal((ChangeEntityType.UserLogin, ChangeAction.Updated), (entry.EntityType, entry.Action));
            Assert.Equal(await StoredPasswordHashAsync("user@example.com"), ChangePayload.Deserialize<UserLogin>(entry.Payload!).Credential);
        }

        [Fact]
        public async Task UpdateRolesAsync_LogsTheUserWithTheNewRoles()
        {
            User user = await CreateUserAsync("user@example.com");
            long before = await ChangeLog.GetLatestSequenceAsync();

            await Services.GetRequiredService<IUserService>().UpdateRolesAsync(user.Id, new[] { UserRoles.Admin });

            ChangeLogEntry entry = Assert.Single(await ChangeLog.GetAfterAsync(before, 100));
            Assert.Equal((ChangeEntityType.User, ChangeAction.Updated), (entry.EntityType, entry.Action));
            Assert.Equal(new[] { UserRoles.Admin }, ChangePayload.Deserialize<User>(entry.Payload!).Roles);
        }

        [Fact]
        public async Task DeleteUserAsync_LogsTheirAccessLoginAndPasskeyGoneBeforeThem()
        {
            Shelf shelf = await CreateShelfAsync();
            User user = await CreateUserAsync("user@example.com");
            await GrantService.SetAsync(shelf, user.Id, ShelfAccessPermission.Read);
            Passkey passkey = new Passkey
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                CredentialId = "credential",
                PublicKey = "public-key",
                Transports = ["internal"],
                Name = "Laptop",
                CreatedAt = TestInstants.Now,
            };
            await Services.InTransactionAsync(async (provider, session) =>
            {
                await provider.GetRequiredService<IPasskeyRepository>().InsertAsync(passkey, session);
                return true;
            });
            long before = await ChangeLog.GetLatestSequenceAsync();

            await Services.GetRequiredService<IUserService>().DeleteUserAsync(user.Id);

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(
                new[] { ChangeEntityType.Passkey, ChangeEntityType.ShelfGrant, ChangeEntityType.UserLogin },
                entries.SkipLast(1).Select(entry => entry.EntityType).Order(StringComparer.Ordinal));
            Assert.Equal(ChangeEntityType.User, entries[^1].EntityType);
            Assert.All(entries, entry => Assert.Equal(ChangeAction.Purged, entry.Action));
        }

        [Fact]
        public async Task DeleteAsync_ShelfWithAGrantAndAKey_LogsThemGoneBeforeTheShelf()
        {
            Shelf shelf = await CreateShelfAsync();
            User user = await CreateUserAsync("user@example.com");
            await GrantService.SetAsync(shelf, user.Id, ShelfAccessPermission.Read);
            await KeyService.CreateAsync(shelf, "app", ShelfPermission.Read);
            long before = await ChangeLog.GetLatestSequenceAsync();

            await ShelfService.DeleteAsync(shelf);

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(
                new[] { ChangeEntityType.ShelfGrant, ChangeEntityType.ShelfKeyGrant, ChangeEntityType.ShelfKey, ChangeEntityType.Directory, ChangeEntityType.Shelf },
                entries.Select(entry => entry.EntityType));
            Assert.All(entries, entry => Assert.Equal(ChangeAction.Purged, entry.Action));
        }

        [Fact]
        public async Task CreateAsync_Shelf_LogsTheShelfThenItsRoot()
        {
            long before = await ChangeLog.GetLatestSequenceAsync();

            Shelf shelf = await CreateShelfAsync();

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(
                new[] { (ChangeEntityType.Shelf, shelf.Id), (ChangeEntityType.Directory, entries[1].EntityId) },
                entries.Select(entry => (entry.EntityType, entry.EntityId)));
            Assert.Equal(TestInstants.Now, entries[0].CreatedAt);
        }

        [Fact]
        public async Task AppendAsync_StatesOfRowsAFileOwns_NameTheirFileAsOwnerAndNoOtherStateDoes()
        {
            long before = await ChangeLog.GetLatestSequenceAsync();
            ShelfFile file = await StoreTextAsync(await CreateShelfAsync(), "/a.txt", "a");
            User user = await CreateUserAsync("user@example.com");
            FileReactionRecord reaction = FileReactionRecord.Of(file.Id, new ShelfCallerReference(ShelfCallerKind.User, user.Id), FileReaction.Good, TestInstants.Now);

            await Services.InTransactionAsync((provider, session) => provider.GetRequiredService<IFileReactionRepository>().AddAsync(reaction, session));
            await Services.SetFileDocumentAsync(file.Id, "{}");

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(
                [ChangeEntityType.FilePluginMetadata, ChangeEntityType.FileReaction],
                entries.Where(entry => entry.OwnerId == file.Id).Select(entry => entry.EntityType).Order(StringComparer.Ordinal));
            Assert.All(entries.Where(entry => !ChangeEntityType.IsOwnedByFile(entry.EntityType)), entry => Assert.Null(entry.OwnerId));
        }

        [Fact]
        public async Task StoreAsync_OverAFileWithRowsItOwns_LogsTheirCopiesWithTheNewFileAsOwner()
        {
            Shelf shelf = await CreateShelfAsync();
            ShelfFile old = await StoreTextAsync(shelf, "/a.txt", "old");
            await GiveReactionAsync(old.Id);
            await Services.SetFileDocumentAsync(old.Id, "{}");
            long before = await ChangeLog.GetLatestSequenceAsync();

            ShelfFile stored = await StoreTextAsync(shelf, "/a.txt", "new", overwrite: true);

            IReadOnlyList<ChangeLogEntry> owned = OwnedByFiles(await ChangeLog.GetAfterAsync(before, 100));
            Assert.Equal([ChangeEntityType.FilePluginMetadata, ChangeEntityType.FileReaction], owned.Select(entry => entry.EntityType).Order(StringComparer.Ordinal));
            Assert.All(owned, entry => Assert.Equal(stored.Id, entry.OwnerId));
        }

        [Fact]
        public async Task UpdateAndRestore_RowsAFileOwns_AreLoggedWithTheirFileAsOwner()
        {
            Shelf shelf = await CreateShelfAsync();
            ShelfFile file = await StoreTextAsync(shelf, "/a.txt", "a");
            await GiveReactionAsync(file.Id);
            await Services.SetFileDocumentAsync(file.Id, "{}");
            long before = await ChangeLog.GetLatestSequenceAsync();

            await Services.SetFileDocumentAsync(file.Id, """{"a":1}""");
            TrashEntry deletion = await FileService.DeleteFileAsync(shelf, EntryReference.ForId(file.Id));
            await TrashService.RestoreAsync(shelf, deletion.DeletionId);

            IReadOnlyList<ChangeLogEntry> owned = OwnedByFiles(await ChangeLog.GetAfterAsync(before, 100));
            Assert.Contains((ChangeEntityType.FilePluginMetadata, ChangeAction.Updated), owned.Select(entry => (entry.EntityType, entry.Action)));
            Assert.Contains(ChangeEntityType.FileReaction, owned.Select(entry => entry.EntityType));
            Assert.All(owned, entry => Assert.Equal(file.Id, entry.OwnerId));
        }

        [Fact]
        public async Task AppendAsync_RowAFileOwnsLoggedBeforeItIsWritten_Throws()
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Services.InTransactionAsync(async (provider, session) =>
            {
                await provider.GetRequiredService<IChangeLogRepository>().AppendAsync(ChangeEntityType.FileReaction, Guid.NewGuid(), ChangeAction.Added, new { }, TestInstants.Now, session);
                return true;
            }));
        }

        [Fact]
        public async Task DeleteByIdAsync_Reaction_LogsItGoneWithItsFileAsOwner()
        {
            ShelfFile file = await StoreTextAsync(await CreateShelfAsync(), "/a.txt", "a");
            User user = await CreateUserAsync("user@example.com");
            FileReactionRecord reaction = FileReactionRecord.Of(file.Id, new ShelfCallerReference(ShelfCallerKind.User, user.Id), FileReaction.Good, TestInstants.Now);
            await Services.InTransactionAsync((provider, session) => provider.GetRequiredService<IFileReactionRepository>().AddAsync(reaction, session));
            long before = await ChangeLog.GetLatestSequenceAsync();

            await Services.InTransactionAsync((provider, session) => provider.GetRequiredService<IFileReactionRepository>().DeleteByIdAsync(reaction.Id, TestInstants.Now, session));

            ChangeLogEntry entry = Assert.Single(await ChangeLog.GetAfterAsync(before, 100));
            Assert.Equal((ChangeEntityType.FileReaction, reaction.Id, ChangeAction.Purged, null, file.Id), (entry.EntityType, entry.EntityId, entry.Action, entry.Payload, entry.OwnerId));
        }

        [Fact]
        public async Task DeleteOfPluginAsync_LogsEachDocumentGoneWithItsFileAsOwner()
        {
            Shelf shelf = await CreateShelfAsync();
            List<Guid> files = new List<Guid>();
            foreach (string path in new[] { "/a.txt", "/b.txt" })
            {
                ShelfFile file = await StoreTextAsync(shelf, path, "a");
                await Services.SetFileDocumentAsync(file.Id, "{}");
                files.Add(file.Id);
            }

            long before = await ChangeLog.GetLatestSequenceAsync();

            await Services.InTransactionAsync((provider, session) => provider.GetRequiredService<IFilePluginMetadataRepository>().DeleteOfPluginAsync(TestPluginMetadata.Plugin, TestInstants.Now, session));

            IReadOnlyList<ChangeLogEntry> entries = await ChangeLog.GetAfterAsync(before, 100);
            Assert.Equal(files.Order(), entries.Select(entry => entry.OwnerId!.Value).Order());
            Assert.All(entries, entry => Assert.Equal((ChangeEntityType.FilePluginMetadata, ChangeAction.Purged), (entry.EntityType, entry.Action)));
        }

        [Fact]
        public async Task PurgeExpiredAsync_LogsThePurgeWithoutAnOwner()
        {
            Shelf shelf = await CreateShelfAsync();
            ShelfFile file = await StoreTextAsync(shelf, "/a.txt", "a");
            await FileService.DeleteFileAsync(shelf, EntryReference.ForId(file.Id));
            Clock.Advance(Options.RestoreWindow + TimeSpan.FromSeconds(1));
            long before = await ChangeLog.GetLatestSequenceAsync();

            await TrashService.PurgeExpiredAsync(CancellationToken.None);

            Assert.Null(Assert.Single(await ChangeLog.GetAfterAsync(before, 100)).OwnerId);
        }

        private static IReadOnlyList<ChangeLogEntry> OwnedByFiles(IReadOnlyList<ChangeLogEntry> entries)
        {
            return entries.Where(entry => ChangeEntityType.IsOwnedByFile(entry.EntityType)).ToList();
        }

        /// <summary>A new user's reaction to the file.</summary>
        private async Task GiveReactionAsync(Guid fileId)
        {
            User user = await CreateUserAsync($"{Guid.NewGuid():N}@example.com");
            FileReactionRecord reaction = FileReactionRecord.Of(fileId, new ShelfCallerReference(ShelfCallerKind.User, user.Id), FileReaction.Good, TestInstants.Now);
            await Services.InTransactionAsync((provider, session) => provider.GetRequiredService<IFileReactionRepository>().AddAsync(reaction, session));
        }

        private async Task<string?> StoredPasswordHashAsync(string email)
        {
            return (await Services.GetRequiredService<IUserLoginRepository>().GetCredentialsByEmailAsync(email))?.PasswordHash;
        }
    }
}
