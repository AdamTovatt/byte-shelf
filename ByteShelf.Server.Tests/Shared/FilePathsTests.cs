using ByteShelf.Server.Shared.IO;

namespace ByteShelf.Server.Tests.Shared
{
    /// <summary>Where a path leads.</summary>
    public sealed class FilePathsTests
    {
        [Theory]
        [InlineData("/a/b", "/a", true)]
        [InlineData("/a", "/a", true)]
        [InlineData("/a/..b", "/a", true)]
        [InlineData("/ab", "/a", false)]
        [InlineData("/a/../b", "/a", false)]
        [InlineData("/", "/a", false)]
        public void IsInside_ComparesWholeNames(string path, string folder, bool expected)
        {
            Assert.Equal(expected, FilePaths.IsInside(path, folder));
        }
    }
}
