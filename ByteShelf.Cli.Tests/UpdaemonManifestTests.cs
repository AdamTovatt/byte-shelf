using System.Text.Json;
using System.Xml.Linq;
using ByteShelf.Cli.Commands;
using ByteShelf.Cli.Tests.TestUtilities;

namespace ByteShelf.Cli.Tests
{
    /// <summary>What <c>updaemon.json</c> promises updaemon of the CLI, which nothing reads before a release is installed.</summary>
    public sealed class UpdaemonManifestTests
    {
        private static readonly JsonElement Manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository.Root, "ByteShelf.Cli", "updaemon.json"))).RootElement;

        [Fact]
        public void Executable_IsTheBinaryTheCliPublishes()
        {
            Assert.Equal(typeof(CliApp).Assembly.GetName().Name, Manifest.GetProperty("executable").GetString());
        }

        [Fact]
        public void Command_IsTheOneTheDotnetToolInstalls()
        {
            string toolCommand = XDocument.Load(Path.Combine(Repository.Root, "ByteShelf.Cli", "ByteShelf.Cli.csproj"))
                .Descendants("ToolCommandName")
                .Single()
                .Value;

            Assert.Equal(toolCommand, Manifest.GetProperty("command").GetString());
        }
    }
}
