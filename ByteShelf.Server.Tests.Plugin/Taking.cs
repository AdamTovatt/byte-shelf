namespace ByteShelf.Server.Tests.Plugin
{
    /// <summary>A service of the plugin's made from one of the server's.</summary>
    /// <param name="service">The server's.</param>
    public sealed class Taking<T>(T service)
        where T : class
    {
        public T Service { get; } = service;
    }
}
