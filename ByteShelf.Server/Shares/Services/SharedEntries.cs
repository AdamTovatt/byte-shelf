using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Derived.Models;
using ByteShelf.Server.Derived.Services;
using ByteShelf.Server.Links.Models;
using ByteShelf.Server.Links.Services;
using ByteShelf.Server.Metadata.Services;
using ByteShelf.Server.Shared.Errors;
using ByteShelf.Server.Shares.Models;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Storage.Repositories;
using ByteShelf.Server.Storage.Services;
using ByteShelfCommon;

namespace ByteShelf.Server.Shares.Services
{
    /// <summary>A share link opened: its maker's access as it is now, when it runs out, and what it shares as it is now.</summary>
    /// <remarks>
    /// Its kinds are the two below alone; a switch over them still ends in an arm that throws, as C# has no
    /// closed hierarchies to prove it needs none.
    /// </remarks>
    public abstract record OpenedShare(ShelfAccess Access, DateTimeOffset ExpiresAt);

    /// <summary>A file link opened, with its live, plain file.</summary>
    public sealed record OpenedFileShare(ShelfAccess Access, DateTimeOffset ExpiresAt, FileRecord File) : OpenedShare(Access, ExpiresAt);

    /// <summary>A folder link opened, with its live folder, which is neither encrypted nor inside an encrypted one.</summary>
    public sealed record OpenedFolderShare(ShelfAccess Access, DateTimeOffset ExpiresAt, DirectoryRecord Folder) : OpenedShare(Access, ExpiresAt);

    /// <summary>
    /// What a share link reaches, the one place the rule lives, as the link is made and at each use: its file,
    /// or what is under its folder as it is at each use, never anything encrypted (an encrypted folder below
    /// it, and all that is under that, is left out) nor anything outside it. Whatever names an entry, a path or an id, the entry is reached by
    /// walking down from the shared folder by name, so nothing else is reached. Paths are below what the link
    /// shares, and nothing answered names the shelf or a path from its root.
    /// </summary>
    /// <remarks>
    /// A read of a file through a link takes a <see cref="ReachedFile"/>, which only <see cref="FileAsync"/>
    /// makes, so a read the rule has not passed cannot be written: <b>a new read of a file through a link must
    /// take one too</b>, here, rather than hand the shelf of <see cref="OpenedShare.Access"/> to a service.
    /// </remarks>
    public sealed class SharedEntries
    {
        /// <summary>
        /// A file a request through a link names, as the rule reached it (<see cref="FileAsync"/>), with its path
        /// below what the link shares: what every read of a file through the link takes.
        /// </summary>
        public sealed class ReachedFile
        {
            private ReachedFile(OpenedShare share, FileRecord file, string path)
            {
                Share = share;
                File = file;
                Path = path;
            }

            public OpenedShare Share { get; }

            public FileRecord File { get; }

            public string Path { get; }

            /// <summary>
            /// The one way one is made, nested here so that nothing outside can call the constructor: the file
            /// <paramref name="path"/> or <paramref name="id"/> names, reached by <paramref name="entries"/>' rule.
            /// </summary>
            internal static async Task<ReachedFile> ReachAsync(SharedEntries entries, OpenedShare share, string? path, Guid? id)
            {
                (FileRecord file, string reachedPath) = share switch
                {
                    OpenedFileShare shared => FileOf(shared, path, id),
                    OpenedFolderShare shared => await entries.FileBelowAsync(shared, path, id),
                    _ => throw new InvalidOperationException("No file is defined for this share."),
                };
                return new ReachedFile(share, file, reachedPath);
            }
        }

        /// <summary>What a link's holder is told of a code that names no link, or one that ran out, was revoked or lost its maker's access.</summary>
        public const string NotValid = "This link is not valid, has run out or was revoked.";

        /// <summary>How refusals name what a link shares: never by its path, which its holder is not told.</summary>
        public const string Named = "What this link shares";

        /// <summary>A shared shelf root's name: the root has none of its own, and a page never names the shelf.</summary>
        public const string RootName = "Shared folder";

        private readonly ShareLinks _shareLinks;
        private readonly ShelfTree _shelfTree;
        private readonly ShelfEncryption _encryption;
        private readonly IDirectoryRepository _directoryRepository;
        private readonly IFileRepository _fileRepository;
        private readonly IDerivedListing _derived;
        private readonly IFileService _fileService;
        private readonly IDerivedFileService _derivedFiles;
        private readonly FileMetadataService _metadata;

        public SharedEntries(
            ShareLinks shareLinks,
            ShelfTree shelfTree,
            ShelfEncryption encryption,
            IDirectoryRepository directoryRepository,
            IFileRepository fileRepository,
            IDerivedListing derived,
            IFileService fileService,
            IDerivedFileService derivedFiles,
            FileMetadataService metadata)
        {
            _shareLinks = shareLinks;
            _shelfTree = shelfTree;
            _encryption = encryption;
            _directoryRepository = directoryRepository;
            _fileRepository = fileRepository;
            _derived = derived;
            _fileService = fileService;
            _derivedFiles = derivedFiles;
            _metadata = metadata;
        }

        /// <summary>
        /// A link to the file or folder <paramref name="reference"/> names, made by <paramref name="access"/>'s
        /// caller, which works for <paramref name="lifetime"/>, or for <c>ShareLink.Lifetime.Default</c> when null.
        /// A file's link opens as <paramref name="opens"/>, the file itself when null; a folder's always as a page.
        /// </summary>
        /// <exception cref="ArgumentException">The lifetime is one <c>ShareLink.Lifetime.Normalize</c> refuses, or a folder's link is asked to open as a file.</exception>
        /// <exception cref="NotFoundException">The reference names no live file or folder.</exception>
        /// <exception cref="ConflictException">It is encrypted, or is a folder inside an encrypted one.</exception>
        public async Task<ShareLink> CreateLinkAsync(ShelfAccess access, EntryReference reference, ShareOpens? opens, TimeSpan? lifetime)
        {
            // Files and folders share one namespace, and ids are unique, so a reference names one or the other.
            string named = $"'{reference}'";
            ShareLinkTarget target;
            if (await FindFileAsync(access.Shelf.Id, reference, named) is FileRecord file)
            {
                target = new FileShareTarget(file.Id, opens ?? ShareOpens.File);
            }
            else if (await FindFolderAsync(access.Shelf.Id, reference, named) is DirectoryRecord folder)
            {
                target = opens == ShareOpens.File
                    ? throw new ArgumentException($"{named} is a folder, and a folder's link opens as a page.", nameof(opens))
                    : new FolderShareTarget(folder.Id);
            }
            else
            {
                throw new NotFoundException($"There is no file or folder {named} on the shelf '{access.Shelf.Name}'.");
            }

            return await _shareLinks.CreateAsync(access, target, lifetime);
        }

        /// <summary>A link that opens as a page, opened: what its page reads, through <c>/api/shares/{code}</c>.</summary>
        /// <exception cref="NotFoundException">No such link, it is one that opens as the file, or as <see cref="OpenAsync"/>.</exception>
        /// <exception cref="ConflictException">As <see cref="OpenAsync"/>.</exception>
        public async Task<OpenedShare> OpenPageAsync(string code)
        {
            // A link that opens as the file is the file's contents at /s/{code} alone: none of what a page reads.
            FoundLink<ShareLinkTarget> found = await _shareLinks.FindAsync(code) is { Target.Opens: ShareOpens.Page } page
                ? page
                : throw new NotFoundException(NotValid);

            return await OpenAsync(found);
        }

        /// <summary>A link found, opened: its maker's access as it is now, and what it shares as it is now.</summary>
        /// <exception cref="NotFoundException">Its maker has no access to the shelf any more, or what it shares is gone or in the trash.</exception>
        /// <exception cref="ConflictException">What it shares is encrypted, or is a folder inside an encrypted one.</exception>
        public async Task<OpenedShare> OpenAsync(FoundLink<ShareLinkTarget> found)
        {
            return found.Target switch
            {
                FileShareTarget target => await OpenFileAsync(found, target),
                FolderShareTarget target => await OpenFolderAsync(found, target),
                _ => throw new InvalidOperationException($"No share is defined for a {found.Target.Entry} link."),
            };
        }

        /// <summary>A file link opened, as <see cref="OpenAsync"/>, with its target as it is narrowed.</summary>
        private async Task<OpenedFileShare> OpenFileAsync(FoundLink<ShareLinkTarget> found, FileShareTarget target)
        {
            ShelfAccess access = await _shareLinks.ResolveAsync(found, NotValid);
            FileRecord file = await FindFileAsync(access.Shelf.Id, EntryReference.ForId(target.FileId), Named) ?? throw Gone();
            return new OpenedFileShare(access, found.Link.ExpiresAt, file);
        }

        /// <summary>A folder link opened, as <see cref="OpenAsync"/>, with its target as it is narrowed.</summary>
        private async Task<OpenedFolderShare> OpenFolderAsync(FoundLink<ShareLinkTarget> found, FolderShareTarget target)
        {
            ShelfAccess access = await _shareLinks.ResolveAsync(found, NotValid);
            DirectoryRecord folder = await FindFolderAsync(access.Shelf.Id, EntryReference.ForId(target.DirectoryId), Named) ?? throw Gone();
            return new OpenedFolderShare(access, found.Link.ExpiresAt, folder);
        }

        /// <summary>What the link shares, as its page first shows it.</summary>
        public Share Describe(OpenedShare share)
        {
            return share switch
            {
                OpenedFileShare file => new Share
                {
                    Entry = SharedEntryKind.File,
                    Name = file.File.Name,
                    ExpiresAt = share.ExpiresAt,
                    File = ToSharedFile(file.File, PathOf(file.File)),
                },
                OpenedFolderShare folder => new Share { Entry = SharedEntryKind.Folder, Name = NameOf(folder.Folder), ExpiresAt = share.ExpiresAt },
                _ => throw new InvalidOperationException("No description is defined for this share."),
            };
        }

        /// <summary>
        /// The file a request through the link names, with its path below what the link shares: by
        /// <paramref name="path"/> below the shared folder or by <paramref name="id"/>, exactly one, or for a
        /// file link by neither, or by its own id or path (<c>/</c> and its name).
        /// </summary>
        /// <exception cref="ArgumentException">Both are given, neither for a folder link, or the path is not one.</exception>
        /// <exception cref="NotFoundException">The link reaches no such file.</exception>
        public Task<ReachedFile> FileAsync(OpenedShare share, string? path, Guid? id)
        {
            return ReachedFile.ReachAsync(this, share, path, id);
        }

        /// <summary>
        /// The file a page's request names, as <see cref="FileAsync"/> reaches it, through the link
        /// <paramref name="code"/> names, opened as <see cref="OpenPageAsync"/> opens it.
        /// </summary>
        /// <exception cref="ArgumentException">As <see cref="FileAsync"/>.</exception>
        /// <exception cref="NotFoundException">As <see cref="OpenPageAsync"/> and <see cref="FileAsync"/>.</exception>
        /// <exception cref="ConflictException">As <see cref="OpenPageAsync"/>.</exception>
        public async Task<ReachedFile> PageFileAsync(string code, string? path, Guid? id)
        {
            return await FileAsync(await OpenPageAsync(code), path, id);
        }

        /// <summary>As <see cref="FileAsync"/>, for a file link: its file, by neither, its own id or its own path.</summary>
        private static (FileRecord File, string Path) FileOf(OpenedFileShare share, string? path, Guid? id)
        {
            if (path == null && id == null)
            {
                return (share.File, PathOf(share.File));
            }

            EntryReference reference = EntryReference.From(path, id);
            return reference.Id == share.File.Id || reference.Path == PathOf(share.File)
                ? (share.File, PathOf(share.File))
                : throw NotReached();
        }

        /// <summary>As <see cref="FileAsync"/>, for a folder link: a file under its folder, by its path or its id.</summary>
        private async Task<(FileRecord File, string Path)> FileBelowAsync(OpenedFolderShare share, string? path, Guid? id)
        {
            DirectoryRecord folder = share.Folder;
            EntryReference named = EntryReference.From(path, id);
            string relativePath = named.Path ?? await RelativePathOfAsync(folder, named.Id!.Value, share.Access.Shelf.Id) ?? throw NotReached();
            if (relativePath == ShelfPath.Root)
            {
                throw NotReached();
            }

            // By id too, the file is the one reached from the folder by its path, or none: an id elsewhere,
            // or one only an encrypted folder holds, reaches nothing.
            DirectoryRecord? directory = await WalkAsync(folder, ShelfPath.GetNames(ShelfPath.GetParent(relativePath)));
            FileRecord? file = directory == null ? null : await _fileRepository.GetLiveByNameAsync(directory.Id, ShelfPath.GetName(relativePath));
            return file is { Encrypted: false } && (named.Id == null || file.Id == named.Id)
                ? (file, relativePath)
                : throw NotReached();
        }

        /// <summary>The contents of a file the link reaches, for the caller to send and dispose.</summary>
        /// <exception cref="NotFoundException">The file has gone since.</exception>
        /// <exception cref="ConflictException">It was encrypted in place since.</exception>
        public async Task<FileContent> OpenContentAsync(ReachedFile reached)
        {
            FileContent content = await _fileService.GetContentAsync(reached.Share.Access.Shelf, EntryReference.ForId(reached.File.Id));

            // Checked again: the file keeps its id when it is encrypted in place, which it may have been since.
            if (content.File.Encrypted)
            {
                await content.DisposeAsync();
                throw ShelfEncryption.SharedFileEncrypted(Named);
            }

            return content;
        }

        /// <summary>What a plugin made of a file the link reaches, as <c>GET files/derived</c> serves it, for the caller to send.</summary>
        public Task<DerivedFile> GetDerivedAsync(ReachedFile reached, DerivedKind kind, CancellationToken cancellationToken)
        {
            return _derivedFiles.GetAsync(reached.Share.Access.Shelf, EntryReference.ForId(reached.File.Id), kind, cancellationToken);
        }

        /// <summary>What plugins found in the contents of a file the link reaches (<see cref="SharedFileDocuments"/>).</summary>
        public async Task<SharedFileDocuments> GetDocumentsAsync(ReachedFile reached)
        {
            return new SharedFileDocuments { Contents = await _metadata.GetContentsDocumentsAsync(reached.File) };
        }

        /// <summary>A folder under a folder link, at <paramref name="path"/> below the shared folder (the shared folder itself when null).</summary>
        /// <exception cref="ArgumentException">The path is not one.</exception>
        /// <exception cref="NotFoundException">The link shares a file, or reaches no such folder.</exception>
        public async Task<SharedFolderListing> ListAsync(OpenedShare share, string? path)
        {
            if (share is not OpenedFolderShare shared)
            {
                throw new NotFoundException("This link shares a file, not a folder.");
            }

            string relativePath = path == null ? ShelfPath.Root : ShelfPath.Normalize(path);
            DirectoryRecord directory = await WalkAsync(shared.Folder, ShelfPath.GetNames(relativePath))
                ?? throw new NotFoundException($"This link reaches no folder '{relativePath}'.");

            IReadOnlyList<DirectoryWithPlainCount> folders = await _directoryRepository.GetLivePlainChildrenAsync(directory.Id);
            IReadOnlyList<FileRecord> files = await _fileRepository.GetLiveInDirectoryAsync(directory.Id);

            return new SharedFolderListing
            {
                Name = NameOf(directory),
                Path = relativePath,
                Folders = folders
                    .Select(child => new SharedFolder
                    {
                        Name = child.Directory.Name,
                        Path = ShelfPath.Combine(relativePath, child.Directory.Name),
                        ItemCount = child.PlainItemCount,
                    })
                    .ToList(),
                Files = files
                    .Where(file => !file.Encrypted)
                    .Select(file => ToSharedFile(file, ShelfPath.Combine(relativePath, file.Name)))
                    .ToList(),
            };
        }

        /// <summary>The live file <paramref name="reference"/> names, which a link may share; null when there is none.</summary>
        /// <param name="named">How a refusal names it.</param>
        /// <exception cref="ConflictException">It is encrypted, or is inside an encrypted folder, as a plain file stored there before the folder was encrypted is.</exception>
        private async Task<FileRecord?> FindFileAsync(Guid shelfId, EntryReference reference, string named)
        {
            FileRecord? file = await _shelfTree.FindFileAsync(shelfId, reference);
            if (file != null)
            {
                ShelfEncryption.RequireSharedFile(file.Encrypted, named);
                await _encryption.RequireSharedFolderAsync(file.DirectoryId, named);
            }

            return file;
        }

        /// <summary>The live folder <paramref name="reference"/> names, which a link may share; null when there is none.</summary>
        /// <param name="named">How a refusal names it.</param>
        /// <exception cref="ConflictException">It is encrypted, or is inside an encrypted folder.</exception>
        private async Task<DirectoryRecord?> FindFolderAsync(Guid shelfId, EntryReference reference, string named)
        {
            DirectoryRecord? folder = await _shelfTree.FindDirectoryAsync(shelfId, reference);
            if (folder != null)
            {
                await _encryption.RequireSharedFolderAsync(folder.Id, named);
            }

            return folder;
        }

        /// <summary>
        /// The live directory below <paramref name="folder"/> by <paramref name="names"/>, the folder itself for
        /// none, walking only through live directories that are not encrypted; null when there is none.
        /// </summary>
        private async Task<DirectoryRecord?> WalkAsync(DirectoryRecord folder, IEnumerable<string> names)
        {
            DirectoryRecord current = folder;
            foreach (string name in names)
            {
                DirectoryRecord? child = await _directoryRepository.GetLiveChildAsync(current.Id, name);
                if (child == null || child.EncryptionCheck != null)
                {
                    return null;
                }

                current = child;
            }

            return current;
        }

        /// <summary>
        /// The path below <paramref name="folder"/> the live file <paramref name="fileId"/> has on the shelf, which
        /// <see cref="WalkAsync"/> then checks; null for a file elsewhere, in the trash, or on another shelf.
        /// </summary>
        private async Task<string?> RelativePathOfAsync(DirectoryRecord folder, Guid fileId, Guid shelfId)
        {
            FileRecord? file = await _fileRepository.GetByIdAsync(fileId);
            if (file == null || file.ShelfId != shelfId || file.DeletedAt != null)
            {
                return null;
            }

            IReadOnlyList<string> folderNames = await _directoryRepository.GetPathNamesAsync(folder.Id);
            IReadOnlyList<string> directoryNames = await _directoryRepository.GetPathNamesAsync(file.DirectoryId);
            if (directoryNames.Count < folderNames.Count || !directoryNames.Take(folderNames.Count).SequenceEqual(folderNames, StringComparer.Ordinal))
            {
                return null;
            }

            return directoryNames.Skip(folderNames.Count).Append(file.Name).Aggregate(ShelfPath.Root, ShelfPath.Combine);
        }

        private SharedFile ToSharedFile(FileRecord file, string path)
        {
            return new SharedFile
            {
                Id = file.Id,
                Name = file.Name,
                Path = path,
                ContentType = file.ContentType,
                SizeBytes = file.SizeBytes,
                Sha256 = file.Sha256,
                UpdatedAt = file.UpdatedAt,
                Derived = _derived.Of(file),
            };
        }

        /// <summary>A shared file's path below what its link shares: it is the whole of that.</summary>
        private static string PathOf(FileRecord sharedFile)
        {
            return ShelfPath.Combine(ShelfPath.Root, sharedFile.Name);
        }

        /// <summary>The name a page shows for a folder it reaches.</summary>
        private static string NameOf(DirectoryRecord folder)
        {
            return folder.IsRoot ? RootName : folder.Name;
        }

        private static NotFoundException Gone()
        {
            return new NotFoundException($"{Named} is not there any more.");
        }

        private static NotFoundException NotReached()
        {
            return new NotFoundException("This link reaches no such file.");
        }
    }
}
