// EasyReasy.Plugins' types with what this server's plugins have (Services/ByteShelfPluginHost.cs). The server's tests link this file.
global using LoadedPlugin = EasyReasy.Plugins.LoadedPlugin<ByteShelfCommon.PluginDeclaration, ByteShelf.Server.Plugins.Models.PluginRegistrations>;
global using PluginCatalog = EasyReasy.Plugins.PluginCatalog<ByteShelfCommon.PluginDeclaration, ByteShelf.Server.Plugins.Models.PluginRegistrations>;
global using PluginLoader = EasyReasy.Plugins.PluginLoader<ByteShelf.Plugins.IByteShelfPlugin, ByteShelfCommon.PluginDeclaration, ByteShelf.Server.Plugins.Models.PluginRegistrations>;
global using PluginManifest = EasyReasy.Plugins.PluginManifest<ByteShelfCommon.PluginDeclaration>;
