using System.Net;
using System.Net.Http.Json;
using ByteShelf.Server.ChangeLog.Models;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfCommon;
using EasyReasy.Database;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.Reactions
{
    /// <summary>Reactions over HTTP: a key as the reactor and reader, who sees which reactor's name, and what goes with the user or key that reacted.</summary>
    public sealed class ReactionEndpointTests : IAsyncLifetime
    {
        private ServerTestHost _host = null!;
        private ShelfFile _file = null!;

        public async Task InitializeAsync()
        {
            _host = await ServerTestHost.StartAsync();
            await _host.CreateShelfAsync("docs");
            _file = await _host.PutAsAdminAsync("docs", "/a.txt", "a"u8.ToArray(), "text/plain");
        }

        public async Task DisposeAsync()
        {
            await _host.DisposeAsync();
        }

        [Fact]
        public async Task GetReactions_ReactionOfAKey_NamesTheKeyToAnAdminOnly()
        {
            using HttpClient key = await _host.CreateKeyClientAsync("docs", ShelfPermission.Read);
            await TestReactions.ReactAsync(key, "docs", "/a.txt", FileReaction.Good);
            await TestReactions.ReactAsync(_host.AdminClient, "docs", "/a.txt", FileReaction.Good);
            await _host.GrantMemberAsync("docs", ShelfAccessPermission.Read);
            using HttpClient member = await _host.CreateSignedInClientAsync(ServerTestHost.MemberEmail);

            IReadOnlyList<GivenReaction> toAdmin = await GetReactionsAsync(_host.AdminClient);
            IReadOnlyList<GivenReaction> toMember = await GetReactionsAsync(member);

            Assert.Equal([(ReactorKind.Key, "test program"), (ReactorKind.User, "Admin")], toAdmin.Select(given => (given.ReactorKind, given.ReactorName)));
            Assert.Equal([(ReactorKind.Key, (string?)null), (ReactorKind.User, "Admin")], toMember.Select(given => (given.ReactorKind, given.ReactorName)));
        }

        [Fact]
        public async Task SetReactions_AsAKey_MarksTheKeysOwnAndFindsThemByMyReaction()
        {
            await _host.PutAsAdminAsync("docs", "/b.txt", "b"u8.ToArray(), "text/plain");
            using HttpClient key = await _host.CreateKeyClientAsync("docs", ShelfPermission.Read);
            using HttpClient otherKey = await _host.CreateKeyClientAsync("docs", ShelfPermission.Read);
            await TestReactions.ReactAsync(key, "docs", "/a.txt", FileReaction.ToLookAt);
            await TestReactions.ReactAsync(otherKey, "docs", "/b.txt", FileReaction.ToLookAt);
            await TestReactions.ReactAsync(_host.AdminClient, "docs", "/b.txt", FileReaction.ToLookAt);

            ShelfFile listedToKey = (await key.GetFromJsonAsync<ShelfFile>("/api/shelves/docs/files?path=/a.txt"))!;
            ShelfFile listedToAdmin = (await _host.AdminClient.GetFromJsonAsync<ShelfFile>("/api/shelves/docs/files?path=/a.txt"))!;
            FileSearchResults found = (await key.GetFromJsonAsync<FileSearchResults>("/api/shelves/docs/search?myReaction=toLookAt"))!;

            Assert.Equal(["toLookAt 1 mine"], TestReactions.CountsOf(listedToKey));
            Assert.Equal(["toLookAt 1"], TestReactions.CountsOf(listedToAdmin));
            Assert.Equal("/a.txt", Assert.Single(found.Files).Path);
        }

        [Fact]
        public async Task SetReactions_NoKindNamed_AnswersBadRequestAndChangesNothing()
        {
            HttpResponseMessage response = await _host.AdminClient.PutAsJsonAsync("/api/shelves/docs/files/reactions", new SetReactionsRequest { Paths = ["/a.txt"], Given = true });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Empty(await GetReactionsAsync(_host.AdminClient));
        }

        [Fact]
        public async Task DeleteKey_KeyThatReacted_LogsTheRemovalOfEachReactionWithItsFile()
        {
            CreatedShelfKey created = await _host.CreateKeyAsync("docs", ShelfPermission.Read);
            using HttpClient key = _host.CreateKeyClient(created.Secret);
            await TestReactions.ReactAsync(key, "docs", "/a.txt", FileReaction.Good);
            await TestReactions.ReactAsync(key, "docs", "/a.txt", FileReaction.Done);

            (await _host.AdminClient.DeleteAsync($"/api/keys/{created.Key.Id}")).EnsureSuccessStatusCode();

            Assert.Empty(await GetReactionsAsync(_host.AdminClient));
            Assert.Equal(2, await CountReactionRemovalsOfTheFileAsync());
        }

        [Fact]
        public async Task DeleteUser_UserWhoReacted_LogsTheRemovalOfTheirReactionWithItsFile()
        {
            await _host.GrantMemberAsync("docs", ShelfAccessPermission.Read);
            using HttpClient member = await _host.CreateSignedInClientAsync(ServerTestHost.MemberEmail);
            await TestReactions.ReactAsync(member, "docs", "/a.txt", FileReaction.Love);
            await TestReactions.ReactAsync(_host.AdminClient, "docs", "/a.txt", FileReaction.Love);

            (await _host.AdminClient.DeleteAsync($"/api/users/{_host.MemberId}")).EnsureSuccessStatusCode();

            Assert.Equal([ReactorKind.User], (await GetReactionsAsync(_host.AdminClient)).Select(given => given.ReactorKind));
            Assert.Equal(1, await CountReactionRemovalsOfTheFileAsync());
        }

        /// <summary>How many reactions the log has as removed that name the file as their owner.</summary>
        private async Task<long> CountReactionRemovalsOfTheFileAsync()
        {
            await using IDbSession session = await _host.TestRoot.SessionFactory.CreateSessionAsync();
            return await TestQueries.CountAsync(session, $"change_log WHERE entity_type = '{ChangeEntityType.FileReaction}' AND payload IS NULL AND owner_id = '{_file.Id:D}'");
        }

        private static async Task<IReadOnlyList<GivenReaction>> GetReactionsAsync(HttpClient client)
        {
            return (await client.GetFromJsonAsync<IReadOnlyList<GivenReaction>>("/api/shelves/docs/files/reactions?path=/a.txt"))!;
        }
    }
}
