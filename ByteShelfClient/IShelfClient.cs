using ByteShelfCommon;

namespace ByteShelfClient
{
    /// <summary>
    /// One shelf: its files and directories, its trash, and for admins its settings, grants and keys.
    /// Files and directories are named by an <see cref="EntryReference"/>, which a path
    /// (<c>"/invoices/march.pdf"</c>) or an id converts to. A path that breaks the rules of
    /// <see cref="ShelfPath"/>, or a content type that is not a media type, throws
    /// <see cref="ArgumentException"/> before anything is sent; every
    /// failure the server reports is a <see cref="ByteShelfException"/> with one of
    /// <see cref="ErrorCodes"/>.
    /// </summary>
    public interface IShelfClient
    {
        /// <summary>The shelf's name, as it was given to <see cref="IByteShelfClient.Shelf"/>.</summary>
        string Name { get; }

        /// <summary>The shelf with its quota and what it uses.</summary>
        Task<ShelfInfo> GetInfoAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Renames the shelf and sets its quota (null for none); admins only. After a rename, reach the
        /// shelf through <see cref="IByteShelfClient.Shelf"/> with the new name.
        /// </summary>
        Task<ShelfInfo> UpdateAsync(string name, long? quotaBytes, CancellationToken cancellationToken = default);

        /// <summary>Deletes the shelf, which must hold nothing, the trash included; admins only.</summary>
        Task DeleteAsync(CancellationToken cancellationToken = default);

        /// <summary>The directories and files in a directory, by name; the root when none is given.</summary>
        Task<DirectoryListing> ListAsync(EntryReference? directory = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// One page of the live directories and files under a directory, at any depth or down to
        /// <see cref="TreeQuery.Depth"/>, by path; the whole shelf from its root when
        /// <paramref name="query"/> is null. A query <see cref="TreeQuery.Normalize"/> refuses throws
        /// <see cref="ArgumentException"/> before anything is sent.
        /// </summary>
        Task<DirectoryTree> ListTreeAsync(TreeQuery? query = null, CancellationToken cancellationToken = default);

        /// <summary>A file's record.</summary>
        Task<ShelfFile> GetFileAsync(EntryReference file, CancellationToken cancellationToken = default);

        /// <summary>
        /// What the file's contents say about it, as the server read them after the file was stored. Its
        /// <see cref="FileMetadata.ReadAt"/> is null before then, and for good for an encrypted file or a
        /// type the server does not read (<see cref="FileMetadata.Readable"/> false), and always from the
        /// in-memory client, which reads no contents. Beside it, what installed plugins keep about the file
        /// (<see cref="FileMetadata.Plugins"/>).
        /// </summary>
        Task<FileMetadata> GetFileMetadataAsync(EntryReference file, CancellationToken cancellationToken = default);

        /// <summary>
        /// Writes the document the installed plugin <paramref name="plugin"/> keeps about a file, whole, or
        /// removes it with null, and answers what the plugin keeps about the file then.
        /// <paramref name="expectedVersion"/> is the version it replaces
        /// (<see cref="PluginFileDetails.FileVersion"/>), a removed one's included, null for a first write;
        /// another version there is a conflict. Not found for a plugin that is not installed. Needs write
        /// access, and moves no <see cref="ShelfFile.UpdatedAt"/>.
        /// </summary>
        /// <remarks>
        /// The document stays when the file is encrypted, readable by the server and whoever may read the shelf,
        /// so it must hold nothing read from the file's contents.
        /// </remarks>
        Task<PluginFileDetails> SetPluginDocumentAsync(EntryReference file, string plugin, PluginDocument? document, int? expectedVersion, CancellationToken cancellationToken = default);

        /// <summary>
        /// Stores <paramref name="content"/>, read from its current position to its end, as the file at
        /// <paramref name="path"/>, creating any missing directory above it. Large content is sent in
        /// chunks; content of unknown length is first buffered to a temporary file. A file already at
        /// the path is refused unless <see cref="UploadOptions.Overwrite"/> is set, which moves it to the
        /// trash.
        /// </summary>
        Task<ShelfFile> UploadAsync(string path, Stream content, UploadOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Swaps <paramref name="file"/>'s contents in place for <paramref name="content"/>, as the record
        /// was read: encrypting a plain file (<paramref name="encrypted"/> true, an age file) or decrypting
        /// an encrypted one. The file keeps its id, path, type and description; its old contents are gone
        /// at once, on replicas too, never to the trash, unless another file holds the same ones. Throws a
        /// conflict when its contents changed since <paramref name="file"/> was read, when the swap would
        /// not flip its encryption, or would leave a plain file under an encrypted directory. Needs write
        /// access.
        /// </summary>
        /// <remarks>
        /// <paramref name="encrypted"/> says what the client made of the bytes, and only the flip of
        /// <paramref name="file"/>'s own flag is taken.
        /// </remarks>
        Task<ShelfFile> SwapContentAsync(ShelfFile file, Stream content, bool encrypted, CancellationToken cancellationToken = default);

        /// <summary>
        /// Opens a file's contents for reading. Dispose the stream when done. Reading it to the end
        /// checks the bytes against the file's SHA-256 and throws <see cref="IOException"/> if they differ.
        /// </summary>
        Task<Stream> OpenReadAsync(EntryReference file, CancellationToken cancellationToken = default);

        /// <summary>
        /// Opens what a plugin of the server's made from a file's contents, which is made first when it is missing.
        /// Dispose the answer when done. A <see cref="ByteShelfException"/> of code
        /// <see cref="ErrorCodes.NotReady"/> says it is still being made, for the caller to ask again; one of
        /// <see cref="ErrorCodes.NotFound"/> that there is none, as no plugin makes it from the file, it could not be
        /// made, or the file is encrypted. The in-memory client has none of any file.
        /// </summary>
        Task<DerivedFileContent> OpenDerivedAsync(EntryReference file, DerivedKind kind, CancellationToken cancellationToken = default);

        /// <summary>
        /// Opens part of a file's contents: <paramref name="length"/> bytes from <paramref name="offset"/>, or to
        /// the end when <paramref name="length"/> is null, with the file's total length, to seek in a video or
        /// answer a browser's <c>Range</c> request. A range running past the end is cut at the end; one starting
        /// at or past the end is refused with <see cref="ErrorCodes.RangeNotSatisfiable"/>, except offset 0 with
        /// no length, which answers an empty file as an empty range. Dispose the range when done.
        /// </summary>
        /// <remarks>
        /// <para>
        /// With <paramref name="expectedSha256"/> (a file's <see cref="ShelfFile.Sha256"/>), the range is read
        /// only from those contents: if the file holds others now, it is refused with
        /// <see cref="ErrorCodes.ContentChanged"/> rather than answering bytes of other contents.
        /// </para>
        /// <para>
        /// A part of a file cannot be checked against its SHA-256, so only a range that turns out to be the whole
        /// file is checked, as <see cref="OpenReadAsync"/>'s stream is. An encrypted file's range is over its
        /// stored age bytes, as <see cref="OpenReadAsync"/> reads them.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="offset"/> is negative or <paramref name="length"/> is not positive, thrown before
        /// anything is sent.
        /// </exception>
        /// <exception cref="ArgumentException"><paramref name="expectedSha256"/> is not 64 hex digits, thrown before anything is sent.</exception>
        Task<ShelfFileRange> OpenReadRangeAsync(EntryReference file, long offset, long? length = null, string? expectedSha256 = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// A link that shares the file or folder <paramref name="entry"/> names with someone who has no access,
        /// working without signing in for <paramref name="lifetime"/> (<c>ShareLink.Lifetime.Default</c> when
        /// null, whole minutes up to <c>ShareLink.Lifetime.Max</c>) until <see cref="RevokeLinkAsync"/> ends it
        /// sooner. A file's link opens as <paramref name="opens"/>: the file's contents when null, for a program
        /// or an agent to fetch, or a page showing the file. A folder's opens as a page, where its holder
        /// browses, views and downloads what is under it, encrypted files and folders left out; asking it to
        /// open as the file is refused. It reads with this client's access, checked again each time it is
        /// used. Making one is a read. A lifetime outside those bounds throws <see cref="ArgumentException"/>
        /// before anything is sent.
        /// </summary>
        Task<ShareLink> CreateShareLinkAsync(EntryReference entry, ShareOpens? opens = null, TimeSpan? lifetime = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// A link that stores one file at <paramref name="path"/> when anyone holding it <c>PUT</c>s the
        /// contents to it, without signing in, acting with this client's access (checked again then).
        /// Making one is a store, so a key that may only read cannot, and one that may overwrite needs
        /// write access. Options the rules refuse throw <see cref="ArgumentException"/> before anything
        /// is sent.
        /// </summary>
        Task<UploadLink> CreateUploadLinkAsync(string path, UploadLinkOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// The shelf's share and upload links that have not run out or been revoked, newest first:
        /// those this client made, or every one when it may write on the shelf. Never their URLs.
        /// </summary>
        Task<IReadOnlyList<ShelfLink>> GetLinksAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Ends a link by its id (<see cref="ShareLink.Id"/>, <see cref="UploadLink.Id"/>,
        /// <see cref="ShelfLink.Id"/>), so no request made with it from then on is served; one already
        /// being served finishes. One this client made, or any when it may write on the shelf. Not found
        /// when there is no such link it may see. A replica revokes its own links.
        /// </summary>
        Task RevokeLinkAsync(Guid linkId, CancellationToken cancellationToken = default);

        /// <summary>
        /// The encrypted directory a file stored at <paramref name="path"/> (existing or not) would be
        /// under, with its check, whose password the file must be encrypted with; its
        /// <see cref="PathEncryption.EncryptedBy"/> is null when there is none.
        /// </summary>
        Task<PathEncryption> GetEncryptionAsync(string path, CancellationToken cancellationToken = default);

        /// <summary>
        /// Encrypts a directory with the password <paramref name="check"/> was made with
        /// (<see cref="Encryption.FolderPassword.CreateCheckAsync"/>): from now on every file stored under it
        /// must be encrypted with that password (<see cref="UploadOptions.Encrypted"/>). Its files are not
        /// touched; encrypt them afterwards. Refused (<c>conflict</c>) when it is encrypted already, or is
        /// inside or above an encrypted directory. Needs write access.
        /// </summary>
        Task<ShelfDirectory> EncryptDirectoryAsync(EntryReference directory, string check, CancellationToken cancellationToken = default);

        /// <summary>
        /// Stops encrypting a directory: files stored under it may be plain again. The files there stay
        /// encrypted; decrypt them afterwards. Refused (<c>conflict</c>) when it is not encrypted itself.
        /// </summary>
        Task<ShelfDirectory> RemoveDirectoryEncryptionAsync(EntryReference directory, CancellationToken cancellationToken = default);

        /// <summary>Creates a directory and any missing directory above it; an existing one is answered as it is.</summary>
        Task<ShelfDirectory> CreateDirectoryAsync(string path, CancellationToken cancellationToken = default);

        /// <summary>Moves or renames a file to <paramref name="toPath"/>; the stored contents stay where they are.</summary>
        Task<ShelfFile> MoveFileAsync(EntryReference file, string toPath, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sets a file's description, at most <see cref="FileDescription.MaxLength"/> characters; null or
        /// blank removes it.
        /// </summary>
        Task<ShelfFile> SetDescriptionAsync(EntryReference file, string? description, CancellationToken cancellationToken = default);

        /// <summary>
        /// Moves or renames files and directories, each whichever its path names, as
        /// <paramref name="request"/> lists them: each on its own, in order, so a later one may use a path
        /// an earlier one made (<see cref="EntryBatch"/>). Answers one result per move, in order, each done
        /// or refused with its code; a refused move undoes nothing. A request
        /// <see cref="MoveEntriesRequest.Normalize"/> refuses throws <see cref="ArgumentException"/> before
        /// anything is sent. Needs write access.
        /// </summary>
        Task<IReadOnlyList<EntryMoveResult>> MoveAsync(MoveEntriesRequest request, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sets or removes files' descriptions as <paramref name="request"/> lists them, each on its own,
        /// in order (<see cref="EntryBatch"/>). Answers one result per file, in order, each done or refused
        /// with its code. A request <see cref="SetDescriptionsRequest.Normalize"/> refuses throws
        /// <see cref="ArgumentException"/> before anything is sent. Needs write access.
        /// </summary>
        Task<IReadOnlyList<DescriptionResult>> SetDescriptionsAsync(SetDescriptionsRequest request, CancellationToken cancellationToken = default);

        /// <summary>
        /// Gives files the caller's own reactions, or takes them back, as <paramref name="request"/> lists them, each on
        /// its own, in order (<see cref="EntryBatch"/>); one given already, or not given, is done. Answers one result per
        /// file, in order, each with the file and its reactions or refused with its code. A request
        /// <see cref="SetReactionsRequest.Normalize"/> refuses throws <see cref="ArgumentException"/> before anything is
        /// sent. Any access to the shelf allows it, read-only included; it moves no file's <see cref="ShelfFile.UpdatedAt"/>.
        /// </summary>
        Task<IReadOnlyList<ReactionResult>> SetReactionsAsync(SetReactionsRequest request, CancellationToken cancellationToken = default);

        /// <summary>
        /// A live file's reactions with who gave each, by kind in <see cref="FileReaction"/>'s order, then oldest first: a
        /// user by display name, a key by its name to an admin only.
        /// </summary>
        Task<IReadOnlyList<GivenReaction>> GetReactionsAsync(EntryReference file, CancellationToken cancellationToken = default);

        /// <summary>
        /// One page of the live files that match <paramref name="search"/>, by path. A criterion
        /// <see cref="FileSearch.Normalize"/> refuses throws <see cref="ArgumentException"/> before anything is sent.
        /// </summary>
        Task<FileSearchResults> SearchAsync(FileSearch search, CancellationToken cancellationToken = default);

        /// <summary>
        /// One page of the groups of duplicates <paramref name="search"/> describes, most repeated bytes
        /// first. A criterion or limit <see cref="DuplicateSearch.Normalize"/> refuses throws
        /// <see cref="ArgumentException"/> before anything is sent.
        /// </summary>
        Task<DuplicateSearchResults> FindDuplicatesAsync(DuplicateSearch search, CancellationToken cancellationToken = default);

        /// <summary>Moves or renames a directory, with everything in it, to <paramref name="toPath"/>.</summary>
        Task<ShelfDirectory> MoveDirectoryAsync(EntryReference directory, string toPath, CancellationToken cancellationToken = default);

        /// <summary>Moves a file to the trash.</summary>
        Task<TrashEntry> DeleteFileAsync(EntryReference file, CancellationToken cancellationToken = default);

        /// <summary>Moves a directory and everything in it to the trash, as one deletion.</summary>
        Task<TrashEntry> DeleteDirectoryAsync(EntryReference directory, CancellationToken cancellationToken = default);

        /// <summary>Every deletion that can still be restored, newest first.</summary>
        Task<IReadOnlyList<TrashEntry>> GetTrashAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// One page of what a deletion removed, by the paths it had, without restoring it, with what the
        /// deletion was and the encrypted folder its files were in (<see cref="DeletionTree"/>). Its entries
        /// are what it took at <paramref name="under"/> and below it, that entry first: the file deleted,
        /// or the directory and everything under it, when <paramref name="under"/> is null. A read, so a
        /// replica answers it too, for a file purged on its primary that is still in the replica's trash.
        /// A <paramref name="limit"/> outside 1 to <see cref="TreeQuery.MaxLimit"/> throws
        /// <see cref="ArgumentException"/> before anything is sent. <paramref name="after"/> is the previous
        /// page's <see cref="DirectoryTree.NextCursor"/>, null for the first page.
        /// </summary>
        Task<DeletionTree> ListDeletionAsync(Guid deletionId, string? under = null, string? after = null, int? limit = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Opens the contents of a file a deletion removed, by its id, without restoring it; an encrypted
        /// file's are its age bytes. The stream checks them against the file's SHA-256 as
        /// <see cref="OpenReadAsync"/>'s does.
        /// </summary>
        Task<Stream> OpenDeletedReadAsync(Guid deletionId, Guid fileId, CancellationToken cancellationToken = default);

        /// <summary>As <see cref="OpenDerivedAsync"/>, of a file a deletion removed, by its id.</summary>
        Task<DerivedFileContent> OpenDeletedDerivedAsync(Guid deletionId, Guid fileId, DerivedKind kind, CancellationToken cancellationToken = default);

        /// <summary>Puts back what one deletion removed, where it was.</summary>
        Task RestoreAsync(Guid deletionId, CancellationToken cancellationToken = default);

        /// <summary>Removes everything in the trash for good.</summary>
        Task EmptyTrashAsync(CancellationToken cancellationToken = default);

        /// <summary>Every user granted access to the shelf; admins only.</summary>
        Task<IReadOnlyList<ShelfAccessGrant>> GetGrantsAsync(CancellationToken cancellationToken = default);

        /// <summary>Grants a user access to the shelf, or changes the access they have; admins only.</summary>
        /// <exception cref="ArgumentException"><paramref name="permission"/> is none of the values (<see cref="ShelfGrants.ValidatePermission"/>), thrown before anything is sent.</exception>
        Task<ShelfAccessGrant> SetGrantAsync(Guid userId, ShelfAccessPermission permission, CancellationToken cancellationToken = default);

        /// <summary>Takes a user's access to the shelf away; admins only.</summary>
        Task RemoveGrantAsync(Guid userId, CancellationToken cancellationToken = default);

        /// <summary>The keys with a grant on the shelf, each with all its shelves, never their secrets; admins only.</summary>
        Task<IReadOnlyList<ShelfKeyInfo>> GetKeysAsync(CancellationToken cancellationToken = default);

        /// <summary>Creates a key for a program, working on this shelf, answering its secret, the one time it is shown; admins only.</summary>
        /// <exception cref="ArgumentException"><paramref name="permission"/> is none of the values (<see cref="ShelfKeys.ValidatePermission"/>), thrown before anything is sent.</exception>
        Task<CreatedShelfKey> CreateKeyAsync(string name, ShelfPermission permission, CancellationToken cancellationToken = default);

        /// <summary>Gives an existing key this shelf, or changes what it may do here; admins only.</summary>
        /// <exception cref="ArgumentException"><paramref name="permission"/> is none of the values (<see cref="ShelfKeys.ValidatePermission"/>), thrown before anything is sent.</exception>
        Task<ShelfKeyGrantInfo> SetKeyGrantAsync(Guid keyId, ShelfPermission permission, CancellationToken cancellationToken = default);

        /// <summary>
        /// Takes this shelf from a key, which stops working here; the key is deleted when this was its last
        /// shelf. Admins only. <see cref="IByteShelfClient.DeleteKeyAsync"/> deletes a key from every shelf.
        /// </summary>
        Task RemoveKeyGrantAsync(Guid keyId, CancellationToken cancellationToken = default);
    }
}
