using ByteShelf.Server.Plugins.Services;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfCommon;
using EasyReasy.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.Plugins
{
    /// <summary>What this server's plugins are beside any host's: the fields they declare, and what they share with the server.</summary>
    public sealed class ByteShelfPluginHostTests : IDisposable
    {
        private readonly TestPlugins _plugins = new TestPlugins();

        [Fact]
        public void Read_DeclaredFields_TakesEachInTheOrderGiven()
        {
            string path = _plugins.Add("notes", TestPlugins.Manifest("notes", fields: """
                [
                    { "name": "caption", "label": "Caption", "kind": "text", "document": "file", "searched": true, "listed": true, "more": 1 },
                    { "name": "width", "label": "Width", "kind": "number", "document": "contents", "searched": false, "listed": false },
                    { "name": "due", "label": "Due", "kind": "date", "document": "file", "listed": true },
                    { "name": "done", "label": "Done", "kind": "flag", "document": "file" }
                ]
                """));

            ReadablePlugin<PluginDeclaration> plugin = Assert.IsType<ReadablePlugin<PluginDeclaration>>(ByteShelfPluginHost.CreateLoader().Read(path));

            Assert.Equal(
                [
                    new PluginField("caption", "Caption", PluginFieldKind.Text, PluginDocumentSubject.File, searched: true, listed: true),
                    new PluginField("width", "Width", PluginFieldKind.Number, PluginDocumentSubject.Contents),
                    new PluginField("due", "Due", PluginFieldKind.Date, PluginDocumentSubject.File, listed: true),
                    new PluginField("done", "Done", PluginFieldKind.Flag, PluginDocumentSubject.File),
                ],
                plugin.Manifest.Section.Fields);
        }

        [Theory]
        [InlineData("""{}""", "Its fields must be a list of objects.")]
        [InlineData("""null""", "Its fields must be a list of objects.")]
        [InlineData("""["caption"]""", "Its fields must be a list of objects.")]
        [InlineData("""[{ "label": "A", "kind": "text", "document": "file" }]""", "One of its fields has no name.")]
        [InlineData("""[{ "name": "a b", "label": "A", "kind": "text", "document": "file" }]""", "'a b' is not a field's name: a letter, then letters, digits, hyphens and underscores, 64 characters at most.")]
        [InlineData("""[{ "name": "a", "label": 1, "kind": "text", "document": "file" }]""", "The field 'a' has no label.")]
        [InlineData("""[{ "name": "a", "label": "A", "document": "file" }]""", "The kind of its field 'a' must be one of: text, number, date, flag.")]
        [InlineData("""[{ "name": "a", "label": "A", "kind": "Text", "document": "file" }]""", "The kind of its field 'a' must be one of: text, number, date, flag.")]
        [InlineData("""[{ "name": "a", "label": "A", "kind": "0", "document": "file" }]""", "The kind of its field 'a' must be one of: text, number, date, flag.")]
        [InlineData("""[{ "name": "a", "label": "A", "kind": "text" }]""", "The document of its field 'a' must be one of: contents, file.")]
        [InlineData("""[{ "name": "a", "label": "A", "kind": "text", "document": "file", "searched": "true" }]""", "The searched of its field 'a' must be true or false.")]
        [InlineData("""[{ "name": "a", "label": "A", "kind": "text", "document": "file", "listed": null }]""", "The listed of its field 'a' must be true or false.")]
        [InlineData("""[{ "name": "a", "label": "A", "kind": "flag", "document": "file", "searched": true }]""", "The field 'a' is searched by free text, which only a text field can be.")]
        [InlineData("""[{ "name": "a", "label": "A", "kind": "text", "document": "file" }, { "name": "a", "label": "B", "kind": "flag", "document": "contents" }]""", "The plugin 'notes' declares the field 'a' twice.")]
        public void Read_DeclaredFieldsThatAreNotValid_SaysWhyAndWhichPlugin(string fields, string because)
        {
            UnreadablePlugin<PluginDeclaration> plugin = Assert.IsType<UnreadablePlugin<PluginDeclaration>>(ByteShelfPluginHost.CreateLoader().Read(_plugins.Add("notes", TestPlugins.Manifest("notes", fields: fields))));

            Assert.Equal(("notes", because), (plugin.Skipped.Id, plugin.Skipped.Reason));
        }

        /// <summary>The setting an admin has to look at.</summary>
        [Fact]
        public void LoadAll_APluginsFolderThatIsNotThere_LogsTheSetting()
        {
            RecordingLogger logger = new RecordingLogger();

            Assert.Empty(LoadAll(_plugins.InHome("missing"), logger).Loaded);

            Assert.StartsWith("No plugins are loaded: BYTESHELF_PLUGINS, ", Assert.Single(logger.Messages), StringComparison.Ordinal);
        }

        /// <summary>So that names, paths and keys go by one set of rules. Its deps.json, which leaves ByteShelfCommon out, would hide a copy of its own.</summary>
        [Fact]
        public void LoadAll_APluginBringingByteShelfCommon_GetsTheServersOwn()
        {
            string folder = _plugins.AddServerPlugin("server");
            File.Delete(Path.Combine(folder, Path.ChangeExtension(TestPlugins.ServerAssemblyName, ".deps.json")));
            string common = typeof(ShelfPath).Assembly.Location;
            File.Copy(common, Path.Combine(folder, Path.GetFileName(common)));
            IMvcBuilder mvc = Program.AddServerServicesOnNoRoot();

            Assert.Empty(ByteShelfPluginHost.CreateLoader().LoadAll(_plugins.Path, mvc, new RecordingLogger()).Skipped);

            object greeting = mvc.Services.Single(descriptor => descriptor.ServiceType.Name == "PluginGreeting").ImplementationInstance!;
            Assert.Contains($"CommonLocation = {common}", greeting.ToString(), StringComparison.Ordinal);
        }

        public void Dispose()
        {
            _plugins.Dispose();
        }

        private static PluginCatalog LoadAll(string folder, RecordingLogger logger)
        {
            return ByteShelfPluginHost.CreateLoader().LoadAll(folder, Program.AddServerServicesOnNoRoot(), logger);
        }
    }
}
