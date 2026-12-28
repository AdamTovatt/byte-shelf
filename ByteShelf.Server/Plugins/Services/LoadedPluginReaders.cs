using ByteShelf.Server.Metadata.Services;
using ByteShelf.Server.Plugins.Models;
using ByteShelf.Server.Plugins.Processes;

namespace ByteShelf.Server.Plugins.Services
{
    /// <summary>The readers of the plugins in the catalog, each run in its plugin's process.</summary>
    internal sealed class LoadedPluginReaders : IPluginReaders
    {
        private readonly PluginProcesses _processes;

        public LoadedPluginReaders(PluginCatalog catalog, PluginProcesses processes)
        {
            _processes = processes;
            All = catalog.Loaded
                .Where(plugin => plugin.Registrations?.Reader != null)
                .Select(plugin => ReaderOf(plugin.Manifest, plugin.Registrations!.Reader!))
                .ToList();
        }

        public IReadOnlyList<PluginReader> All { get; }

        private PluginReader ReaderOf(PluginManifest plugin, PluginReaderRegistration registered)
        {
            PluginTarget target = new PluginTarget(plugin.Id, plugin.Folder);
            return new PluginReader(target.Id, registered.Version, registered.MediaTypes, async (sha256, cancellationToken) =>
            {
                using PluginTurns.Turn turn = _processes.Enter(target.Id, PluginReader.Lane, PluginPriority.Backlog);
                return await _processes.RunAsync(new ReadRun(target, sha256, registered.Version), turn, cancellationToken);
            });
        }
    }
}
