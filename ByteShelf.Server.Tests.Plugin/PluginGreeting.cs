namespace ByteShelf.Server.Tests.Plugin
{
    /// <summary>Whose copy of an assembly it shares with the server the plugin runs with.</summary>
    /// <param name="CommonLocation">Where <c>ByteShelfCommon</c> was loaded from.</param>
    public sealed record PluginGreeting(string CommonLocation);
}
