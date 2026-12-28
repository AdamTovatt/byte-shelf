using EasyReasy.Plugins;

namespace ByteShelf.Server.Plugins.Models
{
    /// <summary>
    /// The loaded plugins' parts in the web UI, for a page that needs no sign-in, such as a share page: only
    /// where each one's module and stylesheet are, which name no version, unlike <see cref="PluginList"/>.
    /// </summary>
    public sealed class PluginModules
    {
        public required IReadOnlyList<PluginModule> Plugins { get; init; }

        /// <summary>Where each of <paramref name="uis"/> is, in their order.</summary>
        public static PluginModules Of(IEnumerable<PluginUi> uis)
        {
            return new PluginModules
            {
                Plugins = uis
                    .Select(ui => new PluginModule { Id = ui.PluginId, ModuleUrl = ui.ModuleAddress, StylesheetUrl = ui.StylesheetAddress })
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
