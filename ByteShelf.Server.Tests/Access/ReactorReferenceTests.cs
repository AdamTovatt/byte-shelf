using ByteShelf.Server.Access.Models;
using ByteShelfCommon;

namespace ByteShelf.Server.Tests.Access
{
    /// <summary>A reactor as the caller it is.</summary>
    public class ReactorReferenceTests
    {
        private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

        [Theory]
        [InlineData(ReactorKind.User, ShelfCallerKind.User)]
        [InlineData(ReactorKind.Key, ShelfCallerKind.Key)]
        public void ToCaller_EachKind_IsTheCallerOfThatKind(ReactorKind kind, ShelfCallerKind callerKind)
        {
            Assert.Equal(new ShelfCallerReference(callerKind, Id), new ReactorReference(kind, Id).ToCaller());
        }
    }
}
