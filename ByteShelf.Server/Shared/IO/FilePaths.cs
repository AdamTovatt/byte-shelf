namespace ByteShelf.Server.Shared.IO
{
    /// <summary>What the framework does not say about a path.</summary>
    public static class FilePaths
    {
        /// <summary>
        /// Whether <paramref name="path"/> is <paramref name="folder"/> or inside it. Compares the paths as
        /// written, without resolving links.
        /// </summary>
        public static bool IsInside(string path, string folder)
        {
            string relative = Path.GetRelativePath(folder, path);
            return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(relative);
        }
    }
}
