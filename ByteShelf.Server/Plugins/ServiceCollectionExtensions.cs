using ByteShelf.Server.Derived.Services;
using ByteShelf.Server.Metadata;
using ByteShelf.Server.Metadata.Services;
using ByteShelf.Server.Plugins.Services;
using ByteShelfCommon;

namespace ByteShelf.Server.Plugins
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Has files' metadata and derived files know the plugins in the <see cref="PluginCatalog"/>. Registered before any is
        /// loaded: a plugin is refused when a service it takes, such as one of the server's, needs one that is not there.
        /// </summary>
        public static IServiceCollection AddPluginServices(this IServiceCollection services)
        {
            services.AddInstalledPlugins(provider => new InstalledPlugins(provider.GetRequiredService<PluginCatalog>().Loaded.Select(plugin => plugin.Manifest.Section)));
            services.AddSingleton<IPluginReaders, LoadedPluginReaders>();
            services.AddSingleton<IDerivedFilePlugins, LoadedDerivedFilePlugins>();
            return services;
        }
    }
}
