namespace ByteShelf.Server.Plugins.Models
{
    /// <summary>
    /// The loaded plugins' parts in the web UI, for a page that needs no sign-in, such as a share page: only
    /// where each one's module and stylesheet are, which name no version, unlike <see cref="PluginList"/>.
    /// </summary>
    public sealed class PluginModules
    {
        public required IReadOnlyList<PluginModule> Plugins { get; init; }

        /// <summary>The parts in the web UI of <paramref name="loaded"/>, in their order, leaving out those with none.</summary>
        public static PluginModules Of(IEnumerable<LoadedPlugin> loaded)
        {
            return new PluginModules
            {
                Plugins = loaded
                    .Where(plugin => plugin.Ui != null)
                    .Select(plugin => new PluginModule { Id = plugin.Manifest.Id, ModuleUrl = plugin.Ui!.ModuleAddress, StylesheetUrl = plugin.Ui.StylesheetAddress })
                    .ToList(),
            };
        }
    }

    /// <summary>One plugin's part in the web UI.</summary>
    public sealed class PluginModule
    {
        public required string Id { get; init; }

        /// <summary>The address of its web UI module.</summary>
        public required string ModuleUrl { get; init; }

        /// <summary>The address of its stylesheet, if it has one.</summary>
        public required string? StylesheetUrl { get; init; }
    }
}
