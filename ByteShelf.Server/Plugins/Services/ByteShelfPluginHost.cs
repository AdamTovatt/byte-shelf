using System.Text.Json;
using ByteShelf.Plugins;
using ByteShelf.Server.Plugins.Models;
using ByteShelfCommon;
using EasyReasy.EnvironmentVariables;
using EasyReasy.Plugins;
using Microsoft.AspNetCore.Authorization;

namespace ByteShelf.Server.Plugins.Services
{
    /// <summary>What this server's plugins are, and what it does with them, for EasyReasy.Plugins to load them by.</summary>
    internal sealed class ByteShelfPluginHost : PluginHost<IByteShelfPlugin, PluginDeclaration, PluginRegistrations>
    {
        public override int Api => PluginApi.Version;

        public override string FolderSetting => EnvironmentVariables.Plugins.Name;

        /// <summary>
        /// <c>ByteShelfCommon</c>, whose rules for names, paths and keys are then the server's own. A break in it, as in the
        /// contract and the framework, which every plugin gets from the server too, raises <see cref="PluginApi.Version"/>.
        /// </summary>
        public override IEnumerable<string> SharedAssemblies => [typeof(ShelfPath).Assembly.GetName().Name!];

        public static PluginLoader CreateLoader()
        {
            return new PluginLoader(new ByteShelfPluginHost());
        }

        /// <summary>As the plugin writes it: guarded by an <c>[Authorize]</c> of its own, and open to anyone without one.</summary>
        public override AuthorizationPolicy? AccessTo(IReadOnlyList<Attribute> attributes)
        {
            return null;
        }

        public override PluginDeclaration ReadSection(JsonElement manifest, PluginIdentity identity)
        {
            return PluginDeclarationReader.Read(manifest, identity);
        }

        public override PluginRegistrations Register(IByteShelfPlugin plugin, PluginManifest manifest, IServiceCollection services)
        {
            PluginBuilder builder = new PluginBuilder(services);
            plugin.Configure(builder);
            return new PluginRegistrations(builder.Reader, builder.Maker);
        }
    }
}
