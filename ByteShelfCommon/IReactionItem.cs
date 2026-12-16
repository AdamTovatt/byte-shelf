namespace ByteShelfCommon
{
    /// <summary>One item of a file's reactions as the server lists them, naming the kind it is about.</summary>
    public interface IReactionItem
    {
        /// <summary>The kind the item is about.</summary>
        FileReaction Reaction { get; }
    }
}
