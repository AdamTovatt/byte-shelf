using ByteShelf.Server.Access.Models;
using ByteShelfCommon;

namespace ByteShelf.Server.Tests.Access
{
    /// <summary>A caller as one text column stores it, and as the API tells a link maker's kind.</summary>
    public class ShelfCallerReferenceTests
    {
        private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

        [Theory]
        [InlineData(ShelfCallerKind.User, "user:6f9619ff-8b86-d011-b42d-00c04fc964ff")]
        [InlineData(ShelfCallerKind.Key, "key:6f9619ff-8b86-d011-b42d-00c04fc964ff")]
        [InlineData(ShelfCallerKind.Connection, "connection:6f9619ff-8b86-d011-b42d-00c04fc964ff")]
        public void Format_EachKind_IsItsWordAndIdAndParsesBack(ShelfCallerKind kind, string stored)
        {
            ShelfCallerReference caller = new ShelfCallerReference(kind, Id);

            Assert.Equal(stored, caller.Format());
            Assert.Equal(caller, ShelfCallerReference.Parse(stored));
        }

        [Theory]
        [InlineData("")]
        [InlineData("user")]
        [InlineData("user:")]
        [InlineData(":6f9619ff-8b86-d011-b42d-00c04fc964ff")]
        [InlineData("app:6f9619ff-8b86-d011-b42d-00c04fc964ff")]
        [InlineData("User:6f9619ff-8b86-d011-b42d-00c04fc964ff")]
        [InlineData("user:6f9619ff8b86d011b42d00c04fc964ff")]
        public void Parse_NotAFormattedCaller_ThrowsFormatException(string stored)
        {
            Assert.Throws<FormatException>(() => ShelfCallerReference.Parse(stored));
        }

        [Theory]
        [InlineData(ShelfCallerKind.User, LinkMakerKind.User)]
        [InlineData(ShelfCallerKind.Key, LinkMakerKind.Key)]
        [InlineData(ShelfCallerKind.Connection, LinkMakerKind.Connection)]
        public void ToLinkMakerKind_EachKind_IsTheApisWordForIt(ShelfCallerKind kind, LinkMakerKind told)
        {
            Assert.Equal(told, new ShelfCallerReference(kind, Id).ToLinkMakerKind());
        }
    }
}
