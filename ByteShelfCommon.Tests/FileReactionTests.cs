using System.Text.Json;

namespace ByteShelfCommon.Tests
{
    /// <summary>How a reaction is named and read back (<see cref="FileReactions"/>), and the rules of a batch of them (<see cref="SetReactionsRequest"/>).</summary>
    public class FileReactionTests
    {
        [Fact]
        public void NameOf_EveryKind_IsItsCamelCaseNameAsJsonWritesIt()
        {
            Assert.Equal(["love", "good", "bad", "funny", "toLookAt", "done"], FileReactions.All.Select(FileReactions.NameOf));
            Assert.All(FileReactions.All, kind => Assert.Equal($"\"{FileReactions.NameOf(kind)}\"", JsonSerializer.Serialize(kind)));
        }

        [Fact]
        public void NameOf_NoKind_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => FileReactions.NameOf((FileReaction)99));
        }

        [Theory]
        [InlineData("toLookAt", FileReaction.ToLookAt)]
        [InlineData("TOLOOKAT", FileReaction.ToLookAt)]
        [InlineData("love", FileReaction.Love)]
        public void TryParse_NameInAnyCase_FindsTheKind(string name, FileReaction kind)
        {
            Assert.True(FileReactions.TryParse(name, out FileReaction parsed));
            Assert.Equal(kind, parsed);
            Assert.Equal(kind, FileReactions.Parse(name));
        }

        [Theory]
        [InlineData("")]
        [InlineData("heart")]
        [InlineData("0")]
        public void TryParse_NoKindsName_FindsNone(string name)
        {
            Assert.False(FileReactions.TryParse(name, out _));
            Assert.Throws<FormatException>(() => FileReactions.Parse(name));
        }

        [Fact]
        public void EmojiOf_EveryKind_IsItsOwn()
        {
            Assert.Equal(FileReactions.All.Count, FileReactions.All.Select(FileReactions.EmojiOf).Distinct().Count());
        }

        [Fact]
        public void Normalize_EachItemItsOwnChange_KeepsTheirOrderWithEveryPathNormalized()
        {
            IReadOnlyList<ReactionChange> changes = new SetReactionsRequest
            {
                Reactions =
                [
                    new ReactionChange { Path = "b/", Reaction = FileReaction.Love, Given = true },
                    new ReactionChange { Path = "/a", Reaction = FileReaction.Done, Given = false },
                ],
            }.Normalize();

            Assert.Equal([("/b", FileReaction.Love, true), ("/a", FileReaction.Done, false)], changes.Select(change => (change.Path, change.Reaction, change.Given)));
        }

        [Fact]
        public void Normalize_PathsWithOneReaction_GivesEachTheSameChange()
        {
            IReadOnlyList<ReactionChange> changes = SetReactionsRequest.ForPaths(["a", "/b/"], FileReaction.Good, given: false).Normalize();

            Assert.Equal([("/a", FileReaction.Good, false), ("/b", FileReaction.Good, false)], changes.Select(change => (change.Path, change.Reaction, change.Given)));
        }

        public static TheoryData<SetReactionsRequest, string> RefusedRequests => new TheoryData<SetReactionsRequest, string>
        {
            { new SetReactionsRequest(), "Give reactions, or paths with one reaction and whether it is given." },
            { new SetReactionsRequest { Paths = ["/a"], Given = true }, "Give reactions, or paths with one reaction and whether it is given." },
            { new SetReactionsRequest { Paths = ["/a"], Reaction = FileReaction.Good }, "Give reactions, or paths with one reaction and whether it is given." },
            {
                new SetReactionsRequest { Reactions = [new ReactionChange { Path = "/a", Reaction = FileReaction.Good, Given = true }], Paths = ["/b"] },
                "Give reactions, or paths with one reaction, not both."
            },
            { new SetReactionsRequest { Reactions = [] }, $"Give 1 to {EntryBatch.MaxItems} reactions; this gives 0." },
            { SetReactionsRequest.ForPaths(Enumerable.Repeat("/a", EntryBatch.MaxItems + 1).ToList(), FileReaction.Good, true), $"Give 1 to {EntryBatch.MaxItems} paths; this gives {EntryBatch.MaxItems + 1}." },
            { SetReactionsRequest.ForPaths(["/a"], (FileReaction)99, true), "99 is none of the reactions there are." },
            { new SetReactionsRequest { Reactions = [new ReactionChange { Path = "/a", Reaction = (FileReaction)99, Given = true }] }, "99 is none of the reactions there are." },
        };

        [Theory]
        [MemberData(nameof(RefusedRequests))]
        public void Normalize_NotOneFormOfAllowedItems_Throws(SetReactionsRequest request, string message)
        {
            Assert.Equal(message, Assert.Throws<ArgumentException>(() => request.Normalize()).Message);
        }
    }
}
