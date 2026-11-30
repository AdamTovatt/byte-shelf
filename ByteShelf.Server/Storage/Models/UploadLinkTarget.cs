namespace ByteShelf.Server.Storage.Models
{
    /// <summary>An upload link's target: where it stores its one file, whether it replaces one there, and the description it stores.</summary>
    public sealed record UploadLinkTarget(string Path, bool Overwrite, string? Description);
}
