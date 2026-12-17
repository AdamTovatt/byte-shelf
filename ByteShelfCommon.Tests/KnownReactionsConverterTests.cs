using System.Text.Json;
using ByteShelfCommon.Serialization;

namespace ByteShelfCommon.Tests
{
    /// <summary>
    /// The reactions a server answers with are read leaving out kinds this version does not know
    /// (<see cref="KnownReactionsConverter{TItem}"/>), and what a client sends is read strictly.
    /// </summary>
    public class KnownReactionsConverterTests
    {
        private const string FileRecord = """
            {"id":"6f1c1e4e-3c55-4c3b-9f1e-4f7a0e8b2d11","shelfId":"6f1c1e4e-3c55-4c3b-9f1e-4f7a0e8b2d12",
            "directoryId":"6f1c1e4e-3c55-4c3b-9f1e-4f7a0e8b2d13","name":"a.png","path":"/a.png","sizeBytes":1,"contentType":"image/png",
            "sha256":"abc","createdAt":"2026-01-01T00:00:00+00:00","updatedAt":"2026-01-01T00:00:00+00:00","encrypted":false,
            "reactions":{REACTIONS}}
            """;

        [Fact]
        public void FileReactions_AKindThisClientDoesNotKnow_IsLeftOutAndTheRestRead()
        {
            ShelfFile file = ReadFile("""[{"reaction":"love","count":2,"mine":true},{"reaction":"starred","count":1,"mine":false},{"reaction":"done","count":1,"mine":false}]""");

            Assert.Equal([(FileReaction.Love, 2, true), (FileReaction.Done, 1, false)], file.Reactions!.Select(count => (count.Reaction, count.Count, count.Mine)));
        }

        [Fact]
        public void FileReactions_AKindNamedInAnyCase_IsRead()
        {
            Assert.Equal([FileReaction.Done, FileReaction.ToLookAt], ReadFile("""[{"reaction":"Done","count":1,"mine":false},{"reaction":"TOLOOKAT","count":1,"mine":false}]""").Reactions!.Select(count => count.Reaction));
        }

        [Fact]
        public void GivenReactions_AKindThisClientDoesNotKnow_IsLeftOutAndTheRestRead()
        {
            const string Given = """
                [{"reaction":"starred","reactorKind":"user","reactorName":"Bea","mine":false,"givenAt":"2026-01-01T00:00:00+00:00"},
                {"reaction":"funny","reactorKind":"key","reactorName":null,"mine":true,"givenAt":"2026-01-02T00:00:00+00:00"}]
                """;

            GivenReaction funny = Assert.Single(ReadGiven(Given));
            Assert.Equal((FileReaction.Funny, ReactorKind.Key, null, true), (funny.Reaction, funny.ReactorKind, funny.ReactorName, funny.Mine));
        }

        [Fact]
        public void GivenReactions_AReactorKindThisClientDoesNotKnow_IsLeftOutAndTheRestRead()
        {
            const string Given = """
                [{"reaction":"love","reactorKind":"robot","reactorName":"Rex","mine":false,"givenAt":"2026-01-01T00:00:00+00:00"},
                {"reaction":"love","reactorKind":"User","reactorName":"Bea","mine":false,"givenAt":"2026-01-02T00:00:00+00:00"}]
                """;

            GivenReaction bea = Assert.Single(ReadGiven(Given));
            Assert.Equal((ReactorKind.User, "Bea"), (bea.ReactorKind, bea.ReactorName));
        }

        /// <summary>Read by camelCase names alone (<see cref="FileReactions_AKindThisClientDoesNotKnow_IsLeftOutAndTheRestRead"/>), so written by them too.</summary>
        [Fact]
        public void FileReactions_EveryKind_IsReadByItsCamelCaseNameAndWrittenBack()
        {
            string reactions = $"[{string.Join(',', FileReactions.All.Select(kind => $$"""{"reaction":"{{FileReactions.NameOf(kind)}}","count":1,"mine":false}"""))}]";

            ShelfFile file = ReadFile(reactions);

            Assert.Equal(FileReactions.All, file.Reactions!.Select(count => count.Reaction));
            Assert.Contains($"\"reactions\":{reactions}", JsonSerializer.Serialize(file, ByteShelfJsonContext.Default.ShelfFile));
        }

        [Fact]
        public void FileReactions_None_IsReadAsNone()
        {
            Assert.Null(ReadFile("null").Reactions);
        }

        [Fact]
        public void FileReactions_Empty_IsReadAsEmpty()
        {
            Assert.Empty(ReadFile("[]").Reactions!);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("""[{"reaction":0,"count":1,"mine":false}]""")]
        [InlineData("""[{"reaction":"love","mine":false}]""")]
        [InlineData("[null]")]
        public void FileReactions_WrongInAnyOtherWay_IsRefused(string reactions)
        {
            Assert.Throws<JsonException>(() => ReadFile(reactions));
        }

        [Fact]
        public void SetReactionsRequest_AKindTheServerDoesNotKnow_IsRefused()
        {
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""{"paths":["/a.png"],"reaction":"starred","given":true}""", ByteShelfJsonContext.Default.SetReactionsRequest));
        }

        private static ShelfFile ReadFile(string reactions)
        {
            return JsonSerializer.Deserialize(FileRecord.Replace("{REACTIONS}", reactions), ByteShelfJsonContext.Default.ShelfFile)!;
        }

        private static IReadOnlyList<GivenReaction> ReadGiven(string given)
        {
            return JsonSerializer.Deserialize(given, ByteShelfJsonContext.Default.IReadOnlyListGivenReaction)!;
        }
    }
}
