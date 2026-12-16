using System.Net.Http.Json;
using ByteShelf.Server.ChangeLog.Models;
using ByteShelf.Server.ChangeLog.Repositories;
using ByteShelf.Server.Storage.Services;
using ByteShelf.Server.Storage.Repositories;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfCommon;
using EasyReasy.Database;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.Replication
{
    /// <summary>
    /// Reactions on a replica: given and taken back as on the primary, brought by a whole copy, passed over with
    /// their purged file, and gone with the key that gave them.
    /// </summary>
    public sealed class ReactionReplicationTests : IAsyncLifetime
    {
        private readonly List<ReplicationPair> _pairs = new List<ReplicationPair>();

        public Task InitializeAsync()
        {
            return Task.CompletedTask;
        }

        public async Task DisposeAsync()
        {
            foreach (ReplicationPair pair in _pairs)
            {
                await pair.DisposeAsync();
            }
        }

        [Fact]
        public async Task Sync_ReactionsGivenAndTakenBackOnThePrimary_FollowOnTheReplica()
        {
            ReplicationPair pair = await StartAsync();
            await pair.PutOnPrimaryAsync("docs", "/a.txt", "a");
            await pair.PairAsync();
            await pair.SyncAsync();

            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/a.txt", FileReaction.Love, given: true);
            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/a.txt", FileReaction.Done, given: true);
            await pair.SyncAsync();
            Assert.Equal(["love 1 mine", "done 1 mine"], await CountsOnReplicaAsync(pair, "/a.txt"));

            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/a.txt", FileReaction.Love, given: false);
            await pair.SyncAsync();
            Assert.Equal(["done 1 mine"], await CountsOnReplicaAsync(pair, "/a.txt"));
        }

        /// <summary>As the primary did, so that the replica's web UI knows which shelf went stale.</summary>
        [Fact]
        public async Task Sync_ReactionsGivenAndTakenBackOnThePrimary_AreLoggedOnTheReplicaWithTheirFile()
        {
            ReplicationPair pair = await StartAsync();
            ShelfFile file = await pair.PutOnPrimaryAsync("docs", "/a.txt", "a");
            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/a.txt", FileReaction.Love);
            await pair.PairAsync();
            await pair.SyncAsync();

            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/a.txt", FileReaction.Good);
            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/a.txt", FileReaction.Love, given: false);
            await pair.SyncAsync();

            List<ChangeLogEntry> reactions = (await pair.Replica.Services.InTransactionAsync((provider, session) => provider.GetRequiredService<IChangeLogRepository>().GetAfterAsync(0, 1000, session)))
                .Where(entry => entry.EntityType == ChangeEntityType.FileReaction)
                .ToList();
            // Love given, good given, love taken back.
            Assert.Equal([ChangeAction.Added, ChangeAction.Added, ChangeAction.Purged], reactions.Select(entry => entry.Action));
            Assert.Equal(reactions[0].EntityId, reactions[2].EntityId);
            Assert.NotEqual(reactions[0].EntityId, reactions[1].EntityId);
            Assert.All(reactions, entry => Assert.Equal(file.Id, entry.OwnerId));
        }

        [Fact]
        public async Task Pair_ReactionsGivenBeforePairing_ComeWithTheWholeCopy()
        {
            ReplicationPair pair = await StartAsync();
            await pair.PutOnPrimaryAsync("docs", "/a.txt", "a");
            using HttpClient key = await pair.Primary.CreateKeyClientAsync("docs", ShelfPermission.Read);
            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/a.txt", FileReaction.Good, given: true);
            await TestReactions.ReactAsync(key, "docs", "/a.txt", FileReaction.Good, given: true);
            await ReplicationPair.CompactPastRetentionAsync(pair.Primary);

            await pair.PairAsync();
            await pair.SyncAsync();

            Assert.Equal(["good 2 mine"], await CountsOnReplicaAsync(pair, "/a.txt"));
        }

        [Fact]
        public async Task Pair_ReactionOfAPurgedFile_IsPassedOver()
        {
            ReplicationPair pair = await StartAsync();
            await pair.PutOnPrimaryAsync("docs", "/a.txt", "a");
            await pair.PutOnPrimaryAsync("docs", "/b.txt", "b");
            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/a.txt", FileReaction.Bad, given: true);
            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/b.txt", FileReaction.Good, given: true);
            await pair.PurgeOnPrimaryAsync("docs", "/a.txt");
            Assert.Equal(2, (await pair.Primary.Services.GetLatestStatesAsync()).Count(entry => entry.EntityType == ChangeEntityType.FileReaction && entry.Payload != null));

            await pair.PairAsync();
            await pair.SyncAsync();

            Assert.Equal(["good 1 mine"], await CountsOnReplicaAsync(pair, "/b.txt"));
            await using IDbSession session = await pair.Replica.TestRoot.SessionFactory.CreateSessionAsync();
            Assert.Equal(1, await TestQueries.CountAsync(session, "file_reaction"));
        }

        [Fact]
        public async Task Sync_KeyRemovedOnThePrimary_TakesItsReactionsOnTheReplica()
        {
            ReplicationPair pair = await StartAsync();
            await pair.PutOnPrimaryAsync("docs", "/a.txt", "a");
            CreatedShelfKey created = await pair.Primary.CreateKeyAsync("docs", ShelfPermission.Read);
            using HttpClient key = pair.Primary.CreateKeyClient(created.Secret);
            await TestReactions.ReactAsync(key, "docs", "/a.txt", FileReaction.ToLookAt, given: true);
            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/a.txt", FileReaction.ToLookAt, given: true);
            await pair.PairAsync();
            await pair.SyncAsync();
            Assert.Equal(["toLookAt 2 mine"], await CountsOnReplicaAsync(pair, "/a.txt"));

            (await pair.Primary.AdminClient.DeleteAsync($"/api/keys/{created.Key.Id}")).EnsureSuccessStatusCode();
            await pair.SyncAsync();

            Assert.Equal(["toLookAt 1 mine"], await CountsOnReplicaAsync(pair, "/a.txt"));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(100)]
        public async Task Sync_FileSwappedBeforeItsContentsWereFetched_BringsItsReactionsWithTheSwap(int pageSize)
        {
            ReplicationPair pair = await StartAsync(pageSize);
            await pair.PairAsync();
            await pair.SyncAsync();

            // The file's entries up to the swap are passed over, as the primary no longer holds those contents.
            ShelfFile file = await pair.PutOnPrimaryAsync("docs", "/a.txt", "a");
            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/a.txt", FileReaction.Good);
            await pair.SwapOnPrimaryAsync("docs", file, "encrypted");
            await pair.SyncAsync();

            Assert.Equal(["good 1 mine"], await CountsOnReplicaAsync(pair, "/a.txt"));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(100)]
        public async Task Sync_FileRestoredAfterTheReplicaPurgedIt_BringsItsReactions(int pageSize)
        {
            ReplicationPair pair = await StartAsync(pageSize);
            ShelfFile file = await pair.PutOnPrimaryAsync("docs", "/folder/a.txt", "a");
            await TestReactions.ReactAsync(pair.Primary.AdminClient, "docs", "/folder/a.txt", FileReaction.Love);
            await pair.PairAsync();
            (await pair.Primary.AdminClient.DeleteAsync("/api/shelves/docs/directories?path=/folder")).EnsureSuccessStatusCode();
            await pair.SyncAsync();
            using (IServiceScope purging = pair.Replica.Services.CreateScope())
            {
                await using ContentsSession session = await purging.ServiceProvider.CreateContentsSessionAsync();
                Assert.True(await purging.ServiceProvider.GetRequiredService<IFileRepository>().PurgeAsync(file.Id, DateTimeOffset.UtcNow, session));
                await session.CommitAsync();
            }

            TrashEntry deleted = Assert.Single((await pair.Primary.AdminClient.GetFromJsonAsync<IReadOnlyList<TrashEntry>>("/api/shelves/docs/trash"))!);
            (await pair.Primary.AdminClient.PostAsync($"/api/shelves/docs/trash/{deleted.DeletionId}/restore", null)).EnsureSuccessStatusCode();
            await pair.SyncAsync();

            Assert.Equal(["love 1 mine"], await CountsOnReplicaAsync(pair, "/folder/a.txt"));
        }

        private async Task<ReplicationPair> StartAsync(int? pageSize = null)
        {
            ReplicationPair pair = await ReplicationPair.StartAsync(pageSize: pageSize);
            _pairs.Add(pair);
            await pair.CreateShelfAsync("docs");
            return pair;
        }

        /// <summary>Each count on the replica's file as "kind count", followed by " mine" when its admin gave it.</summary>
        private static async Task<IEnumerable<string>> CountsOnReplicaAsync(ReplicationPair pair, string path)
        {
            using HttpClient replica = await pair.SignInOnReplicaAsync();
            ShelfFile file = (await replica.GetFromJsonAsync<ShelfFile>($"/api/shelves/docs/files?path={path}"))!;
            return TestReactions.CountsOf(file);
        }
    }
}
