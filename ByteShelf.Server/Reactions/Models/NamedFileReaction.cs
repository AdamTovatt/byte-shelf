namespace ByteShelf.Server.Reactions.Models
{
    /// <summary>A reaction with its reactor's name as stored: a user's display name or a key's name, which only admins are told.</summary>
    public sealed record NamedFileReaction(FileReactionRecord Reaction, string ReactorName);
}
