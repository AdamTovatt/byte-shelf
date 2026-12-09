namespace ByteShelf.Server.Tests.TestUtilities
{
    /// <summary>The repository the tests were built in, for files that ship beside the server and are not part of its build.</summary>
    internal static class Repository
    {
        public static string Root { get; } = Find();

        private static string Find()
        {
            DirectoryInfo? folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "ByteShelf.slnx")))
            {
                folder = folder.Parent;
            }

            return folder?.FullName ?? throw new InvalidOperationException("The tests run from a build in the repository.");
        }
    }
}
