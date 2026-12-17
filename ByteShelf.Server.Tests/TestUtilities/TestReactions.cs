using System.Net.Http.Json;
using ByteShelfCommon;

namespace ByteShelf.Server.Tests.TestUtilities
{
    /// <summary>Giving reactions over HTTP, and a file's reactions as text to compare.</summary>
    public static class TestReactions
    {
        /// <summary>Gives <paramref name="reaction"/> to the file at <paramref name="path"/> on <paramref name="shelf"/> as <paramref name="client"/>, or takes it back; fails the test when it is refused.</summary>
        public static async Task ReactAsync(HttpClient client, string shelf, string path, FileReaction reaction, bool given = true)
        {
            HttpResponseMessage response = await client.PutAsJsonAsync($"/api/shelves/{shelf}/files/reactions", SetReactionsRequest.ForPaths([path], reaction, given));
            response.EnsureSuccessStatusCode();
            Assert.Null(Assert.Single((await response.Content.ReadFromJsonAsync<IReadOnlyList<ReactionResult>>())!).Error);
        }

        /// <summary>Each of the file's counts as "kind count", followed by " mine" when the reader gave it.</summary>
        public static IEnumerable<string> CountsOf(ShelfFile file)
        {
            return (file.Reactions ?? []).Select(count => $"{FileReactions.NameOf(count.Reaction)} {count.Count}{(count.Mine ? " mine" : string.Empty)}");
        }
    }
}
