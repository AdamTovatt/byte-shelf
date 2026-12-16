namespace ByteShelf.Server.ChangeLog.Models
{
    /// <summary>The kinds of entity the change log records, as stored in <c>change_log.entity_type</c>.</summary>
    public static class ChangeEntityType
    {
        public const string Shelf = "shelf";
        public const string Directory = "directory";
        public const string File = "file";
        public const string User = "user";
        public const string UserLogin = "user_login";
        public const string Passkey = "passkey";
        public const string ShelfGrant = "shelf_grant";
        public const string ShelfKey = "shelf_key";
        public const string ShelfKeyGrant = "shelf_key_grant";

        /// <summary>What was read from an object's contents, named by <see cref="Metadata.Models.ObjectMetadata.IdFor"/>.</summary>
        public const string ObjectMetadata = "object_metadata";

        /// <summary>What a plugin's reader found in an object's contents, named by <see cref="Metadata.Models.ContentPluginMetadata.IdFor"/>.</summary>
        public const string ContentPluginMetadata = "content_plugin_metadata";

        /// <summary>What a plugin keeps about a file, named by <see cref="Metadata.Models.FilePluginMetadata.IdFor"/>.</summary>
        public const string FilePluginMetadata = "file_plugin_metadata";

        /// <summary>A reaction a user or key gave a file, named by <see cref="Reactions.Models.FileReactionRecord.IdFor"/>.</summary>
        public const string FileReaction = "file_reaction";

        /// <summary>
        /// The entity types whose rows go with another's unlogged, each with what it goes with. Every removal of the others' is logged.
        /// Each owned by a file is kept in step with it by its <see cref="Storage.Repositories.IFileOwnedRows"/>.
        /// </summary>
        public static IReadOnlyDictionary<string, EntityOwner> Owned { get; } = new Dictionary<string, EntityOwner>
        {
            [FilePluginMetadata] = new EntityOwner(File, "file", "file_plugin_metadata", "file_id"),
            [FileReaction] = new EntityOwner(File, "file", "file_reaction", "file_id"),
        };

        /// <summary>Whether rows of <paramref name="entityType"/> go with a file (<see cref="Owned"/>), as a reaction does.</summary>
        public static bool IsOwnedByFile(string entityType)
        {
            return Owned.TryGetValue(entityType, out EntityOwner? owner) && owner.EntityType == File;
        }

        /// <summary>
        /// The entity types of what was read from contents, by the server or a plugin's reader, each named by an
        /// id made from the contents' SHA-256; the only ones removed as <see cref="ChangeAction.Released"/>.
        /// </summary>
        public static IReadOnlyList<string> ReadFromContents { get; } = [ObjectMetadata, ContentPluginMetadata];

        /// <summary>Where a file's state says whether its contents are encrypted (<see cref="ChangeLogRetention.PlainTraces"/>).</summary>
        public static StateFlag EncryptedFlag { get; } = new StateFlag(File, "$.encrypted");

        /// <summary>
        /// Whether the log forgets an entity of <paramref name="entityType"/>'s earlier states once it changes
        /// or is removed. True for what was read from contents (<see cref="ReadFromContents"/>): a photo
        /// encrypted in place loses it at once, and its position, camera and title must not outlive it in the
        /// log for the compaction window. And for plugins' documents, whose size and how often they are
        /// written nothing else bounds. Not for reactions, though they are toggled often: each state is a few fields that
        /// hold nothing read from contents, so compaction bounds them as it does every entity.
        /// </summary>
        public static bool ForgetsEarlierStates(string entityType)
        {
            return ReadFromContents.Contains(entityType) || entityType == FilePluginMetadata;
        }
    }
}
