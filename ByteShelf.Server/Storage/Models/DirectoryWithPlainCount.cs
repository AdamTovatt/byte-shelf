namespace ByteShelf.Server.Storage.Models
{
    /// <summary>A directory with how many live entries it holds directly that are neither encrypted files nor encrypted directories.</summary>
    public sealed record DirectoryWithPlainCount(DirectoryRecord Directory, int PlainItemCount);
}
