using ByteShelf.Tools;
using ByteShelfCommon;

namespace ByteShelf.Cli.Tests
{
    public sealed class LinkOpensTests
    {
        [Theory]
        [InlineData("page", ShareOpens.Page)]
        [InlineData(" File ", ShareOpens.File)]
        public void Parse_PageOrFile_AnswersIt(string text, ShareOpens opens)
        {
            Assert.Equal(opens, LinkOpens.Parse(text));
        }

        [Fact]
        public void Parse_None_AnswersNull()
        {
            Assert.Null(LinkOpens.Parse(null));
        }

        [Theory]
        [InlineData("")]
        [InlineData("browser")]
        [InlineData("0")]
        public void Parse_NeitherPageNorFile_ThrowsUsageSayingWhatToGive(string text)
        {
            UsageException exception = Assert.Throws<UsageException>(() => LinkOpens.Parse(text));

            Assert.EndsWith("give page or file.", exception.Message, StringComparison.Ordinal);
        }
    }
}
