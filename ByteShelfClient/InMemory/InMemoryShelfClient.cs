using System.Security.Cryptography;
using ByteShelfCommon;
using static ByteShelfClient.InMemory.InMemoryShelf;

namespace ByteShelfClient.InMemory
{
    /// <summary><see cref="IShelfClient"/> over an <see cref="InMemoryStore"/>, for <see cref="InMemoryByteShelfClient.Shelf"/>.</summary>
    internal sealed class InMemoryShelfClient : IShelfClient
    {
        private readonly InMemoryStore _store;

        /// <summary>The user every call acts as (<see cref="InMemoryByteShelfClient.CurrentUser"/>), who makes every link and gives every reaction.</summary>
        private readonly Guid _currentUserId;

        public InMemoryShelfClient(InMemoryStore store, string name, Guid currentUserId)
        {
            _store = store;
            Name = name;
            _currentUserId = currentUserId;
        }

        public string Name { get; }

        public Task<ShelfInfo> GetInfoAsync(CancellationToken cancellationToken = default)
        {
            return Run(cancellationToken, shelf => shelf.ToInfo());
        }

        public Task<ShelfInfo> UpdateAsync(string name, long? quotaBytes, CancellationToken cancellationToken = default)
        {
            return Write(cancellationToken, shelf =>
            {
                InMemoryErrors.Checked(() => ShelfSettings.Validate(name, quotaBytes));
                if (_store.Shelves.Any(other => other != shelf && other.Name == name))
                {
                    throw InMemoryErrors.Conflict($"A shelf called '{name}' already exists.");
                }

                shelf.Name = name;
                shelf.QuotaBytes = quotaBytes;
                return shelf.ToInfo();
            });
        }

        public Task DeleteAsync(CancellationToken cancellationToken = default)
        {
            return Write(cancellationToken, shelf =>
            {
                if (shelf.Files.Count > 0 || shelf.Directories.Count > 1)
                {
                    throw InMemoryErrors.Conflict($"The shelf '{shelf.Name}' still holds files or directories, the trash included; delete them and empty the trash first.");
                }

                _store.RemoveKeyGrantsOn(shelf);
                _store.Shelves.Remove(shelf);
            });
        }

        public Task<DirectoryListing> ListAsync(EntryReference? directory = null, CancellationToken cancellationToken = default)
        {
            return Run(cancellationToken, shelf =>
            {
                DirectoryNode listed = directory == null ? shelf.Root : shelf.GetDirectory(directory);
                return new DirectoryListing
                {
                    Directory = shelf.ToShelfDirectory(listed),
                    Directories = shelf.LiveChildDirectories(listed.Id).OrderBy(child => child.Name, StoredOrder.Instance).Select(shelf.ToListedDirectory).ToList(),
                    Files = shelf.LiveFilesIn(listed.Id).OrderBy(file => file.Name, StoredOrder.Instance).Select(file => shelf.ToListedFile(file, _currentUserId)).ToList(),
                    EncryptedBy = shelf.ToEncryptedFolder(shelf.EncryptedFolderOf(listed.Id)),
                };
            });
        }

        public Task<DirectoryTree> ListTreeAsync(TreeQuery? query = null, CancellationToken cancellationToken = default)
        {
            TreeQuery normalized = (query ?? new TreeQuery()).Normalize();

            return Run(cancellationToken, shelf =>
            {
                DirectoryNode under = shelf.GetDirectory(normalized.Under!);

                // A file is one level below the directory it is in, so its directories stop a level higher.
                IEnumerable<DirectoryNode> directories = shelf.LiveSubtree(under, normalized.Depth).Skip(1);
                IEnumerable<FileNode> files = shelf.LiveSubtree(under, normalized.Depth - 1).SelectMany(directory => shelf.LiveFilesIn(directory.Id));
                return DirectoryTree.Page(
                    shelf.ToShelfDirectory(under),
                    directories.Select(shelf.ToShelfDirectory).Where(entry => IsAfter(entry.Path, normalized.After)),
                    files.Select(file => shelf.ToListedFile(file, _currentUserId)).Where(entry => IsAfter(entry.Path, normalized.After)),
                    normalized.Limit!.Value);
            });
        }

        public Task<ShelfFile> GetFileAsync(EntryReference file, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return Run(cancellationToken, shelf => shelf.ToRecord(shelf.GetFile(file), _currentUserId));
        }

        public Task<FileMetadata> GetFileMetadataAsync(EntryReference file, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);

            // Only the server reads contents, with libraries this package does not carry.
            return Run(cancellationToken, shelf =>
            {
                FileNode node = shelf.GetFile(file);
                Dictionary<string, PluginFileDetails> plugins = _store.Plugins.All
                    .Where(plugin => node.Plugins.ContainsKey(plugin.Id))
                    .ToDictionary(plugin => plugin.Id, plugin => Kept(plugin, node), StringComparer.Ordinal);
                return plugins.Count == 0 ? FileMetadata.None : new FileMetadata { Plugins = plugins };
            });
        }

        public Task<PluginFileDetails> SetPluginDocumentAsync(EntryReference file, string plugin, PluginDocument? document, int? expectedVersion, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(plugin);

            // As the server's FileMetadataService.SetPluginDocumentAsync.
            return Write(cancellationToken, shelf =>
            {
                PluginDeclaration declared = _store.Plugins.Find(plugin) ?? throw InMemoryErrors.NotFound($"There is no plugin '{plugin}' on this server.");
                FileNode node = shelf.GetFile(file);
                int? version = node.Plugins.GetValueOrDefault(plugin)?.Version;
                if (version != expectedVersion)
                {
                    throw InMemoryErrors.Conflict($"What the plugin '{plugin}' keeps about '{file}' has changed since it was read: read it again, then write it.");
                }

                if (version != null || document != null)
                {
                    node.Plugins[plugin] = new PluginRow((version ?? 0) + 1, document);
                }

                return Kept(declared, node);
            });
        }

        private static PluginFileDetails Kept(PluginDeclaration plugin, FileNode node)
        {
            PluginRow? row = node.Plugins.GetValueOrDefault(plugin.Id);
            return PluginFileDetails.Of(plugin, contentsDocument: null, row?.Document, row?.Version);
        }

        public async Task<ShelfFile> UploadAsync(string path, Stream content, UploadOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(content);
            NormalizedUpload upload = NormalizedUpload.Of(path, options);
            byte[] bytes = await ReadAllAsync(content, cancellationToken).ConfigureAwait(false);
            return await Write(cancellationToken, shelf => Store(shelf, upload, bytes)).ConfigureAwait(false);
        }

        public async Task<ShelfFile> SwapContentAsync(ShelfFile file, Stream content, bool encrypted, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(content);
            byte[] bytes = await ReadAllAsync(content, cancellationToken).ConfigureAwait(false);

            return await Write(cancellationToken, shelf =>
            {
                FileNode swapped = shelf.GetFile(EntryReference.ForId(file.Id));
                string path = shelf.ToShelfFile(swapped).Path;
                if (swapped.Sha256 != file.Sha256)
                {
                    throw InMemoryErrors.Conflict($"'{path}' has changed since its contents were read: read it again, then encrypt or decrypt it.");
                }

                shelf.RequireSwap(swapped, path, encrypted);
                InMemoryShelf.RequireAgeFile(encrypted, bytes, path: null);

                // Only what it adds, since the old contents go.
                shelf.RequireRoomFor(Math.Max(0, bytes.LongLength - swapped.Content.LongLength));

                // In place, never to the trash: the old contents are gone, as on the server.
                swapped.Content = bytes;
                swapped.Sha256 = Sha256Of(bytes);
                swapped.Encrypted = encrypted;
                swapped.UpdatedAt = _store.Now;
                return shelf.ToShelfFile(swapped);
            }).ConfigureAwait(false);
        }

        public Task<ShelfFile> SetDescriptionAsync(EntryReference file, string? description, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            string? normalized = FileDescription.Normalize(description);
            return Write(cancellationToken, shelf => Describe(shelf, file, normalized));
        }

        public Task<IReadOnlyList<DescriptionResult>> SetDescriptionsAsync(SetDescriptionsRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            return WriteBatch(
                request.Normalize(),
                (shelf, change) => DescriptionResult.Described(Describe(shelf, EntryReference.ForPath(change.Path), change.Description)),
                DescriptionResult.Refused,
                cancellationToken);
        }

        public Task<IReadOnlyList<ReactionResult>> SetReactionsAsync(SetReactionsRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            return WriteBatch(request.Normalize(), (shelf, change) => ReactionResult.Reacted(React(shelf, change)), ReactionResult.Refused, cancellationToken);
        }

        public Task<IReadOnlyList<GivenReaction>> GetReactionsAsync(EntryReference file, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return Run<IReadOnlyList<GivenReaction>>(cancellationToken, shelf => shelf.GetFile(file).Reactions
                .OrderBy(row => row.Reaction)
                .ThenBy(row => row.GivenAt)
                .Select(row => new GivenReaction
                {
                    Reaction = row.Reaction,
                    ReactorKind = ReactorKind.User,
                    ReactorName = _store.GetUser(row.UserId).DisplayName,
                    Mine = row.UserId == _currentUserId,
                    GivenAt = row.GivenAt,
                })
                .ToList());
        }

        /// <summary>Gives or takes back the current user's reaction, as the server's FileReactionService does; the file's <c>updatedAt</c> stays.</summary>
        private ShelfFile React(InMemoryShelf shelf, ReactionChange change)
        {
            FileNode file = shelf.GetFile(EntryReference.ForPath(change.Path));
            bool given = file.Reactions.Any(row => row.UserId == _currentUserId && row.Reaction == change.Reaction);
            if (change.Given && !given)
            {
                file.Reactions.Add(new ReactionRow(_currentUserId, change.Reaction, _store.Now));
            }
            else if (!change.Given && given)
            {
                file.Reactions.RemoveAll(row => row.UserId == _currentUserId && row.Reaction == change.Reaction);
            }

            return shelf.ToRecord(file, _currentUserId);
        }

        private ShelfFile Describe(InMemoryShelf shelf, EntryReference file, string? normalizedDescription)
        {
            FileNode described = shelf.GetFile(file);
            if (described.Description != normalizedDescription)
            {
                described.Description = normalizedDescription;
                described.UpdatedAt = _store.Now;
            }

            return shelf.ToShelfFile(described);
        }

        /// <summary>
        /// Applies each item of a batch in order, as the server's EntryBatches does: each as
        /// <see cref="Refusable{T}"/> applies a change, its refusal its result. The batch as a whole is
        /// refused before any item: on a replica, or for a shelf that is not there.
        /// </summary>
        private Task<IReadOnlyList<TResult>> WriteBatch<TItem, TResult>(
            IReadOnlyList<TItem> items,
            Func<InMemoryShelf, TItem, TResult> apply,
            Func<TItem, ErrorResponse, TResult> refused,
            CancellationToken cancellationToken)
        {
            return Write<IReadOnlyList<TResult>>(cancellationToken, shelf =>
            {
                List<TResult> results = new List<TResult>(items.Count);
                foreach (TItem item in items)
                {
                    try
                    {
                        results.Add(Refusable(shelf, _ => apply(shelf, item)));
                    }
                    catch (ByteShelfException refusal)
                    {
                        results.Add(refused(item, new ErrorResponse { Message = refusal.Message, Code = refusal.Code }));
                    }
                }

                return results;
            });
        }

        public Task<FileSearchResults> SearchAsync(FileSearch search, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(search);
            FileSearch normalized = search.Normalize();

            return Run(cancellationToken, shelf =>
            {
                // The one-more-than-a-page paging here is also in DirectoryTree.Page and the server's
                // FileService; left as is, since sharing it would reshape working code for a few lines.
                List<ShelfFile> found = Found(shelf, normalized)
                    .Select(file => shelf.ToListedFile(file, _currentUserId))
                    .Where(file => IsAfter(file.Path, normalized.After))
                    .OrderBy(file => file.Path, StoredOrder.Instance)
                    .Take(normalized.Limit!.Value + 1)
                    .ToList();

                List<ShelfFile> page = found.Take(normalized.Limit.Value).ToList();
                return new FileSearchResults { Files = page, NextCursor = found.Count > page.Count ? page[^1].Path : null };
            });
        }

        public Task<DuplicateSearchResults> FindDuplicatesAsync(DuplicateSearch search, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(search);
            DuplicateSearch normalized = search.Normalize();

            return Run(cancellationToken, shelf =>
            {
                IEnumerable<ShelfFile> plain = Found(shelf, normalized)
                    .Where(file => !file.Encrypted && file.Content.Length > 0)
                    .Select(shelf.ToShelfFile);

                return DuplicateSearchResults.Page(plain, normalized.After, normalized.Limit!.Value);
            });
        }

        /// <summary>The live files under the criteria's directory, at any depth, that meet them all: what a search finds.</summary>
        private IEnumerable<FileNode> Found(InMemoryShelf shelf, FileCriteria normalized)
        {
            IReadOnlyList<(PluginFieldFilter Filter, PluginDeclaration Plugin, PluginField Field)> filters =
                InMemoryErrors.Checked(() => _store.Plugins.Check(normalized.PluginFields));

            DirectoryNode under = shelf.GetDirectory(normalized.Under!);
            HashSet<Guid> directories = shelf.LiveSubtree(under).Select(directory => directory.Id).ToHashSet();
            return shelf.Files.Where(file => file.IsLive && directories.Contains(file.DirectoryId) && Matches(normalized, file)
                && filters.All(asked => asked.Filter.Condition.Matches(file.ValueOf(asked.Plugin, asked.Field))));
        }

        public Task<Stream> OpenReadAsync(EntryReference file, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return Run<Stream>(cancellationToken, shelf => new MemoryStream(shelf.GetFile(file).Content, writable: false));
        }

        public Task<DerivedFileContent> OpenDerivedAsync(EntryReference file, DerivedKind kind, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return Run<DerivedFileContent>(cancellationToken, shelf => throw NoDerived(shelf.GetFile(file), kind));
        }

        public Task<ShelfFileRange> OpenReadRangeAsync(EntryReference file, long offset, long? length = null, string? expectedSha256 = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            RangeRequest.Check(offset, length);
            string? expected = expectedSha256 == null ? null : ContentHash.Normalize(expectedSha256);
            return Run(cancellationToken, shelf =>
            {
                FileNode read = shelf.GetFile(file);
                byte[] content = read.Content;

                // As the server weighs If-Range before Range: changed contents are refused whatever the range.
                if (expected != null && read.Sha256 != expected)
                {
                    throw InMemoryErrors.ContentChanged($"'{shelf.ToShelfFile(read).Path}' has changed: it holds the contents {read.Sha256}, not {expected}.");
                }

                if (offset >= content.Length && !RangeRequest.AsksForAll(offset, length))
                {
                    throw InMemoryErrors.RangeNotSatisfiable($"'{shelf.ToShelfFile(read).Path}' holds {content.Length} bytes, so no range starts at {offset}.");
                }

                int count = (int)Math.Min(length ?? long.MaxValue, content.Length - offset);
                return new ShelfFileRange(new MemoryStream(content, (int)offset, count, writable: false), offset, count, content.Length, read.Sha256);
            });
        }

        /// <summary>
        /// A link under the reserved <c>.invalid</c> domain: nothing serves it, but it names the file and
        /// runs out as a server's link would.
        /// </summary>
        public Task<ShareLink> CreateShareLinkAsync(EntryReference entry, ShareOpens? opens = null, TimeSpan? lifetime = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(entry);
            TimeSpan normalized = ShareLink.Lifetime.Normalize(lifetime);
            return Run(cancellationToken, shelf =>
            {
                string named = $"'{entry}'";
                InMemoryShelf.ShareTargetRow target;
                if (shelf.FindFile(entry) is FileNode file)
                {
                    if (file.Encrypted)
                    {
                        throw InMemoryErrors.Conflict($"{named} is encrypted with a password, so it is opened in a client that has the password, never by a link.");
                    }

                    target = new InMemoryShelf.ShareTargetRow(SharedEntryKind.File, file.Id, opens ?? ShareOpens.File);
                }
                else if (shelf.FindDirectory(entry) is DirectoryNode directory)
                {
                    if (opens == ShareOpens.File)
                    {
                        throw InMemoryErrors.Invalid($"{named} is a folder, and a folder's link opens as a page.");
                    }

                    if (shelf.EncryptedFolderOf(directory.Id) != null)
                    {
                        throw InMemoryErrors.Conflict($"{named} is or is inside a folder encrypted with a password, so it is opened in a client that has the password, never by a link.");
                    }

                    target = new InMemoryShelf.ShareTargetRow(SharedEntryKind.Folder, directory.Id, ShareOpens.Page);
                }
                else
                {
                    throw InMemoryErrors.NotFound($"There is no file or folder {named} on this shelf.");
                }

                LinkRow link = AddLink(shelf, target, normalized);
                return new ShareLink
                {
                    Id = link.Id,
                    Url = $"https://byteshelf.invalid/s/{link.Id:N}",
                    Entry = target.Entry,
                    Opens = target.Opens,
                    ExpiresAt = link.ExpiresAt,
                };
            });
        }

        public Task<UploadLink> CreateUploadLinkAsync(string path, UploadLinkOptions? options = null, CancellationToken cancellationToken = default)
        {
            NormalizedUploadLinkRequest request = (options ?? new UploadLinkOptions()).Normalize(path);
            return Write(cancellationToken, shelf =>
            {
                shelf.RequireLinkTarget(request.Path);
                LinkRow link = AddLink(shelf, new InMemoryShelf.UploadTargetRow(request.Path, request.Overwrite, request.Description), request.Lifetime);
                return new UploadLink
                {
                    Id = link.Id,
                    Url = $"https://byteshelf.invalid/api/upload-links/{link.Id:N}",
                    ExpiresAt = link.ExpiresAt,
                    Path = request.Path,
                    Overwrite = request.Overwrite,
                };
            });
        }

        /// <summary>The links that have not run out, newest first: every one, as this client acts as an admin.</summary>
        public Task<IReadOnlyList<ShelfLink>> GetLinksAsync(CancellationToken cancellationToken = default)
        {
            return Run<IReadOnlyList<ShelfLink>>(cancellationToken, shelf => LiveLinks(shelf)
                .OrderByDescending(link => link.CreatedAt)
                .Select(link => ToShelfLink(shelf, link))
                .ToList());
        }

        /// <summary>Revokes a link; on a replica too, as a replica revokes its own.</summary>
        public Task RevokeLinkAsync(Guid linkId, CancellationToken cancellationToken = default)
        {
            return Run(cancellationToken, shelf =>
            {
                LinkRow link = LiveLinks(shelf).FirstOrDefault(each => each.Id == linkId)
                    ?? throw InMemoryErrors.NotFound($"There is no link {linkId:D} on the shelf '{shelf.Name}' that you may revoke.");
                shelf.Links.Remove(link);
                return true;
            });
        }

        public Task<PathEncryption> GetEncryptionAsync(string path, CancellationToken cancellationToken = default)
        {
            string normalizedPath = ShelfPath.Normalize(path);
            return Run(cancellationToken, shelf => new PathEncryption { EncryptedBy = shelf.ToEncryptedFolder(shelf.EncryptedFolderFor(normalizedPath)) });
        }

        public Task<ShelfDirectory> EncryptDirectoryAsync(EntryReference directory, string check, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(directory);
            return Write(cancellationToken, shelf =>
            {
                // As the server's ShelfEncryption.EncryptAsync.
                byte[] bytes = InMemoryErrors.Checked(() => FileEncryption.DecodeCheck(check));
                DirectoryNode encrypted = shelf.GetDirectory(directory);
                string path = shelf.PathOf(encrypted);
                if (encrypted.EncryptionCheck != null)
                {
                    throw InMemoryErrors.Conflict($"'{path}' is encrypted already. Remove its encryption first to give it another password.");
                }

                if (encrypted.ParentId is Guid parentId && shelf.EncryptedFolderOf(parentId) is DirectoryNode above)
                {
                    throw InMemoryErrors.Conflict($"'{path}' is inside the encrypted folder '{shelf.PathOf(above)}', whose password covers it.");
                }

                if (shelf.Descendants(encrypted).Any(descendant => descendant.IsLive && descendant.EncryptionCheck != null))
                {
                    throw InMemoryErrors.Conflict($"A folder under '{path}' is encrypted with its own password. Remove its encryption first.");
                }

                encrypted.EncryptionCheck = bytes;
                return shelf.ToShelfDirectory(encrypted);
            });
        }

        public Task<ShelfDirectory> RemoveDirectoryEncryptionAsync(EntryReference directory, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(directory);
            return Write(cancellationToken, shelf =>
            {
                DirectoryNode plain = shelf.GetDirectory(directory);
                if (plain.EncryptionCheck == null)
                {
                    throw InMemoryErrors.Conflict($"'{shelf.PathOf(plain)}' is not an encrypted folder.");
                }

                plain.EncryptionCheck = null;
                return shelf.ToShelfDirectory(plain);
            });
        }

        public Task<ShelfDirectory> CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
        {
            string normalizedPath = ShelfPath.Normalize(path);
            return Write(cancellationToken, shelf => shelf.ToShelfDirectory(shelf.EnsureDirectory(normalizedPath, _store.Now)));
        }

        public Task<ShelfFile> MoveFileAsync(EntryReference file, string toPath, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            string normalizedPath = ShelfPath.Normalize(toPath);
            return Write(cancellationToken, shelf => MoveFile(shelf, file, normalizedPath));
        }

        public Task<ShelfDirectory> MoveDirectoryAsync(EntryReference directory, string toPath, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(directory);
            string normalizedPath = ShelfPath.Normalize(toPath);
            return Write(cancellationToken, shelf => MoveDirectory(shelf, directory, normalizedPath));
        }

        public Task<IReadOnlyList<EntryMoveResult>> MoveAsync(MoveEntriesRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            return WriteBatch(request.Normalize(), MoveEntry, EntryMoveResult.Refused, cancellationToken);
        }

        /// <summary>One move of a batch, a file's or a directory's, whichever its path names, as the server's EntryBatches makes it.</summary>
        private EntryMoveResult MoveEntry(InMemoryShelf shelf, EntryMove move)
        {
            // Normalized again, as the server does: a path joined for a move into a directory may be too
            // long, which is that move's refusal.
            string normalizedPath = InMemoryErrors.Checked(() => ShelfPath.Normalize(move.ToPath));
            EntryReference entry = EntryReference.ForPath(move.Path);
            try
            {
                return EntryMoveResult.Moved(move, MoveFile(shelf, entry, normalizedPath));
            }
            catch (ByteShelfException notAFile) when (notAFile.IsNotFound)
            {
                // A directory, or nothing: a file move finds nothing only at its own path.
            }

            try
            {
                return EntryMoveResult.Moved(move, MoveDirectory(shelf, entry, normalizedPath));
            }
            catch (ByteShelfException notADirectory) when (notADirectory.IsNotFound)
            {
                throw InMemoryErrors.NotFound($"Neither a file nor a directory is at '{move.Path}' on this shelf.");
            }
        }

        private ShelfFile MoveFile(InMemoryShelf shelf, EntryReference file, string normalizedPath)
        {
            FileNode moved = shelf.GetFile(file);
            if (shelf.ToShelfFile(moved).Path == normalizedPath)
            {
                return shelf.ToShelfFile(moved);
            }

            DateTimeOffset now = _store.Now;
            (DirectoryNode parent, string name) = shelf.PrepareDestination(normalizedPath, now);
            shelf.RequireMove(movedDirectoryId: null, moved.DirectoryId, parent.Id, shelf.ToShelfFile(moved).Path);
            moved.DirectoryId = parent.Id;
            moved.Name = name;
            moved.UpdatedAt = now;
            return shelf.ToShelfFile(moved);
        }

        private ShelfDirectory MoveDirectory(InMemoryShelf shelf, EntryReference directory, string normalizedPath)
        {
            DirectoryNode moved = shelf.GetDirectory(directory);
            if (moved == shelf.Root)
            {
                throw InMemoryErrors.Invalid("The root directory cannot be moved.");
            }

            string currentPath = shelf.PathOf(moved);
            if (currentPath == normalizedPath)
            {
                return shelf.ToShelfDirectory(moved);
            }

            if (normalizedPath.StartsWith(currentPath + ShelfPath.Separator, StringComparison.Ordinal))
            {
                throw InMemoryErrors.Invalid($"'{currentPath}' cannot be moved into itself.");
            }

            EnsurePathsFit(shelf, moved, normalizedPath);
            (DirectoryNode parent, string name) = shelf.PrepareDestination(normalizedPath, _store.Now);
            shelf.RequireMove(moved.Id, moved.ParentId!.Value, parent.Id, currentPath);
            moved.ParentId = parent.Id;
            moved.Name = name;
            return shelf.ToShelfDirectory(moved);
        }

        public Task<TrashEntry> DeleteFileAsync(EntryReference file, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return Write(cancellationToken, shelf =>
            {
                FileNode deleted = shelf.GetFile(file);
                Guid deletionId = Guid.NewGuid();
                Trash(deleted, deletionId, _store.Now);
                return ToTrashEntry(shelf, deletionId);
            });
        }

        public Task<TrashEntry> DeleteDirectoryAsync(EntryReference directory, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(directory);
            return Write(cancellationToken, shelf =>
            {
                DirectoryNode deleted = shelf.GetDirectory(directory);
                if (deleted == shelf.Root)
                {
                    throw InMemoryErrors.Invalid("The root directory cannot be deleted; delete what is in it.");
                }

                // Only live entries are taken: anything under it already in the trash stays in its own
                // deletion, so restoring either brings back exactly what it took.
                Guid deletionId = Guid.NewGuid();
                DateTimeOffset now = _store.Now;
                List<DirectoryNode> taken = new[] { deleted }.Concat(shelf.Descendants(deleted)).Where(node => node.IsLive).ToList();
                foreach (DirectoryNode node in taken)
                {
                    node.DeletedAt = now;
                    node.DeletionId = deletionId;
                }

                foreach (FileNode file in taken.SelectMany(node => shelf.LiveFilesIn(node.Id)).ToList())
                {
                    Trash(file, deletionId, now);
                }

                return ToTrashEntry(shelf, deletionId);
            });
        }

        public Task<IReadOnlyList<TrashEntry>> GetTrashAsync(CancellationToken cancellationToken = default)
        {
            return Run<IReadOnlyList<TrashEntry>>(cancellationToken, shelf => DeletionIds(shelf)
                .Select(deletionId => ToTrashEntry(shelf, deletionId))
                .OrderByDescending(entry => entry.DeletedAt)
                .ThenBy(entry => ShelfPath.GetName(entry.Path), StringComparer.Ordinal)
                .ToList());
        }

        public Task<DeletionTree> ListDeletionAsync(Guid deletionId, string? under = null, string? after = null, int? limit = null, CancellationToken cancellationToken = default)
        {
            TreeQuery normalized = new TreeQuery { Under = under, Limit = limit, After = after }.Normalize();
            string kept = normalized.Under!;
            bool Keeps(string path) => IsAfter(path, normalized.After)
                && (kept == ShelfPath.Root || path == kept || path.StartsWith(kept + "/", StringComparison.Ordinal));

            return Run(cancellationToken, shelf =>
            {
                if (!DeletionIds(shelf).Contains(deletionId))
                {
                    throw InMemoryErrors.NotFound($"There is no restorable deletion {deletionId} in this shelf's trash.");
                }

                List<ShelfDirectory> taken = shelf.Directories.Where(directory => directory.DeletionId == deletionId).Select(shelf.ToShelfDirectory).ToList();
                List<ShelfFile> takenFiles = shelf.Files.Where(file => file.DeletionId == deletionId).Select(file => shelf.ToListedFile(file, _currentUserId)).ToList();

                // A directory's own encryption counts, as it was the folder its files were stored in.
                TrashEntry deletion = ToTrashEntry(shelf, deletionId);
                DirectoryNode container = shelf.Directories.First(directory => directory.Id == TopOf(shelf, deletionId).ContainerId);
                Guid storedIn = kept == ShelfPath.Root
                    ? deletion.Kind == TrashEntryKind.Directory ? deletion.EntryId : container.Id
                    : taken.FirstOrDefault(directory => directory.Path == kept)?.Id
                        ?? takenFiles.FirstOrDefault(file => file.Path == kept)?.DirectoryId
                        ?? throw InMemoryErrors.NotFound($"Deletion {deletionId} took nothing at '{kept}'.");

                return new DeletionTree
                {
                    Deletion = deletion,
                    EncryptedBy = shelf.ToEncryptedFolder(shelf.EncryptedFolderOf(storedIn)),
                    Tree = DirectoryTree.Page(
                        shelf.ToShelfDirectory(container),
                        taken.Where(entry => Keeps(entry.Path)),
                        takenFiles.Where(entry => Keeps(entry.Path)),
                        normalized.Limit!.Value),
                };
            });
        }

        public Task<Stream> OpenDeletedReadAsync(Guid deletionId, Guid fileId, CancellationToken cancellationToken = default)
        {
            return Run<Stream>(cancellationToken, shelf => new MemoryStream(DeletedFile(shelf, deletionId, fileId).Content, writable: false));
        }

        public Task<DerivedFileContent> OpenDeletedDerivedAsync(Guid deletionId, Guid fileId, DerivedKind kind, CancellationToken cancellationToken = default)
        {
            return Run<DerivedFileContent>(cancellationToken, shelf => throw NoDerived(DeletedFile(shelf, deletionId, fileId), kind));
        }

        private static FileNode DeletedFile(InMemoryShelf shelf, Guid deletionId, Guid fileId)
        {
            return shelf.Files.FirstOrDefault(candidate => candidate.Id == fileId && candidate.DeletionId == deletionId)
                ?? throw InMemoryErrors.NotFound($"Deletion {deletionId} in this shelf's trash holds no file {fileId}.");
        }

        private static ByteShelfException NoDerived(FileNode file, DerivedKind kind)
        {
            return InMemoryErrors.NotFound($"The file {file.Id} has no {kind}: the in-memory client makes none.");
        }

        public Task RestoreAsync(Guid deletionId, CancellationToken cancellationToken = default)
        {
            return Write(cancellationToken, shelf =>
            {
                if (!DeletionIds(shelf).Contains(deletionId))
                {
                    throw InMemoryErrors.NotFound($"There is no deletion {deletionId} to restore on this shelf.");
                }

                (Guid containerId, string name) = TopOf(shelf, deletionId);
                DirectoryNode? container = shelf.Directories.FirstOrDefault(directory => directory.Id == containerId);
                string containerPath = shelf.PathOf(containerId);
                string path = ShelfPath.Combine(containerPath, name);
                if (container == null || !container.IsLive)
                {
                    throw InMemoryErrors.Conflict($"'{containerPath}' is in the trash itself; restore it before '{path}'.");
                }

                shelf.EnsureNameAvailable(container.Id, name, path, mayReplaceFile: false);

                // As the server's ShelfEncryption.RequireRestoreAsync.
                bool holdsPlainFile = shelf.Files.Any(file => file.DeletionId == deletionId && !file.Encrypted);
                bool holdsEncryptedDirectory = shelf.Directories.Any(directory => directory.DeletionId == deletionId && directory.EncryptionCheck != null);
                if (shelf.EncryptedFolderOf(container.Id) is DirectoryNode folder && (holdsPlainFile || holdsEncryptedDirectory))
                {
                    throw InMemoryErrors.Conflict(
                        $"'{path}' cannot be restored: the folder it was in is now under the encrypted folder '{shelf.PathOf(folder)}', and what it holds is not encrypted with that folder's password.");
                }

                DateTimeOffset now = _store.Now;
                foreach (DirectoryNode directory in shelf.Directories.Where(directory => directory.DeletionId == deletionId))
                {
                    directory.DeletedAt = null;
                    directory.DeletionId = null;
                }

                foreach (FileNode file in shelf.Files.Where(file => file.DeletionId == deletionId))
                {
                    file.DeletedAt = null;
                    file.DeletionId = null;
                    file.UpdatedAt = now;
                }
            });
        }

        public Task EmptyTrashAsync(CancellationToken cancellationToken = default)
        {
            return Write(cancellationToken, shelf =>
            {
                shelf.Files.RemoveAll(file => !file.IsLive);
                shelf.Directories.RemoveAll(directory => !directory.IsLive);
            });
        }

        public Task<IReadOnlyList<ShelfAccessGrant>> GetGrantsAsync(CancellationToken cancellationToken = default)
        {
            return Run<IReadOnlyList<ShelfAccessGrant>>(cancellationToken, shelf => shelf.Grants.ToList());
        }

        public Task<ShelfAccessGrant> SetGrantAsync(Guid userId, ShelfAccessPermission permission, CancellationToken cancellationToken = default)
        {
            ShelfGrants.ValidatePermission(permission);
            return Write(cancellationToken, shelf =>
            {
                InMemoryStore.UserRow user = _store.GetUser(userId);
                ShelfAccessGrant? existing = shelf.Grants.FirstOrDefault(grant => grant.UserId == userId);
                if (existing?.Permission == permission)
                {
                    return existing;
                }

                DateTimeOffset now = _store.Now;
                ShelfAccessGrant granted = new ShelfAccessGrant
                {
                    ShelfId = shelf.Id,
                    UserId = userId,
                    Email = user.Email,
                    DisplayName = user.DisplayName,
                    Permission = permission,
                    CreatedAt = existing?.CreatedAt ?? now,
                    UpdatedAt = now,
                };

                int index = existing == null ? -1 : shelf.Grants.IndexOf(existing);
                if (index < 0)
                {
                    shelf.Grants.Add(granted);
                }
                else
                {
                    shelf.Grants[index] = granted;
                }

                return granted;
            });
        }

        public Task RemoveGrantAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            return Write(cancellationToken, shelf =>
            {
                if (shelf.Grants.RemoveAll(grant => grant.UserId == userId) == 0)
                {
                    throw InMemoryErrors.NotFound($"User {userId} has no access to the shelf '{shelf.Name}'.");
                }
            });
        }

        public Task<IReadOnlyList<ShelfKeyInfo>> GetKeysAsync(CancellationToken cancellationToken = default)
        {
            return Run<IReadOnlyList<ShelfKeyInfo>>(
                cancellationToken,
                shelf => _store.Keys.Where(key => key.Grants.Any(grant => grant.ShelfId == shelf.Id)).Select(_store.ToInfo).ToList());
        }

        public Task<CreatedShelfKey> CreateKeyAsync(string name, ShelfPermission permission, CancellationToken cancellationToken = default)
        {
            ShelfKeys.ValidatePermission(permission);
            return Write(cancellationToken, shelf =>
            {
                string trimmedName = InMemoryErrors.Checked(() => DisplayText.Validate(name, ShelfKeys.MaxNameLength, "A key's name"));
                InMemoryStore.KeyRow key = new InMemoryStore.KeyRow { Id = Guid.NewGuid(), Name = trimmedName, CreatedAt = _store.Now };
                _store.SetKeyGrant(key, shelf, permission);
                _store.Keys.Add(key);

                string secret = ShelfKeys.SecretPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                return new CreatedShelfKey { Key = _store.ToInfo(key), Secret = secret };
            });
        }

        public Task<ShelfKeyGrantInfo> SetKeyGrantAsync(Guid keyId, ShelfPermission permission, CancellationToken cancellationToken = default)
        {
            ShelfKeys.ValidatePermission(permission);
            return Write(cancellationToken, shelf => _store.ToInfo(_store.SetKeyGrant(_store.GetKey(keyId), shelf, permission)));
        }

        public Task RemoveKeyGrantAsync(Guid keyId, CancellationToken cancellationToken = default)
        {
            return Write(cancellationToken, shelf => _store.RemoveKeyGrant(keyId, shelf));
        }

        private LinkRow AddLink(InMemoryShelf shelf, InMemoryShelf.LinkTargetRow target, TimeSpan lifetime)
        {
            LinkRow link = new LinkRow
            {
                Id = Guid.NewGuid(),
                Target = target,
                MakerId = _currentUserId,
                CreatedAt = _store.Now,
                ExpiresAt = _store.Now + lifetime,
            };

            shelf.Links.Add(link);
            return link;
        }

        /// <summary>
        /// The links listed: not run out, and with their maker, file and folder still there, which the
        /// server removes a link with.
        /// </summary>
        private IEnumerable<LinkRow> LiveLinks(InMemoryShelf shelf)
        {
            return shelf.Links.Where(link => link.ExpiresAt > _store.Now
                && _store.Users.Any(user => user.Id == link.MakerId)
                && link.Target switch
                {
                    InMemoryShelf.ShareTargetRow { Entry: SharedEntryKind.File } share => shelf.Files.Any(file => file.Id == share.EntryId),
                    InMemoryShelf.ShareTargetRow share => shelf.Directories.Any(directory => directory.Id == share.EntryId),
                    _ => true,
                });
        }

        private ShelfLink ToShelfLink(InMemoryShelf shelf, LinkRow link)
        {
            LinkMaker maker = new LinkMaker
            {
                Kind = LinkMakerKind.User,
                Id = link.MakerId,
                Name = _store.Users.Single(user => user.Id == link.MakerId).DisplayName,
                IsCaller = link.MakerId == _currentUserId,
            };

            return link.Target switch
            {
                InMemoryShelf.ShareTargetRow share => new ShareLinkListing
                {
                    Id = link.Id,
                    Entry = share.Entry,
                    EntryId = share.EntryId,
                    Opens = share.Opens,
                    Path = LivePathOf(shelf, share),
                    CreatedBy = maker,
                    CreatedAt = link.CreatedAt,
                    ExpiresAt = link.ExpiresAt,
                },
                InMemoryShelf.UploadTargetRow upload => new UploadLinkListing
                {
                    Id = link.Id,
                    Path = upload.Path,
                    Overwrite = upload.Overwrite,
                    Description = upload.Description,
                    CreatedBy = maker,
                    CreatedAt = link.CreatedAt,
                    ExpiresAt = link.ExpiresAt,
                },
                _ => throw new InvalidOperationException($"No listing is defined for a {link.Target.GetType().Name}."),
            };
        }

        /// <summary>A share link's file or folder as it is now; null while it is in the trash.</summary>
        private static string? LivePathOf(InMemoryShelf shelf, InMemoryShelf.ShareTargetRow share)
        {
            if (share.Entry == SharedEntryKind.File)
            {
                FileNode file = shelf.Files.Single(each => each.Id == share.EntryId);
                return file.IsLive ? shelf.ToShelfFile(file).Path : null;
            }

            DirectoryNode directory = shelf.Directories.Single(each => each.Id == share.EntryId);
            return directory.IsLive ? shelf.ToShelfDirectory(directory).Path : null;
        }

        /// <summary>Runs <paramref name="action"/> on this shelf as <see cref="InMemoryStore.RunAsync{T}"/> does.</summary>
        private Task<T> Run<T>(CancellationToken cancellationToken, Func<InMemoryShelf, T> action)
        {
            return _store.RunAsync(() => Refusable(_store.GetShelf(Name), action), cancellationToken);
        }

        /// <summary>Runs a change to this shelf as <see cref="InMemoryStore.WriteAsync{T}"/> does: refused on a replica before the shelf is looked for.</summary>
        private Task<T> Write<T>(CancellationToken cancellationToken, Func<InMemoryShelf, T> action)
        {
            return _store.WriteAsync(() => Refusable(_store.GetShelf(Name), action), cancellationToken);
        }

        /// <inheritdoc cref="Write{T}(CancellationToken, Func{InMemoryShelf, T})"/>
        private Task Write(CancellationToken cancellationToken, Action<InMemoryShelf> action)
        {
            return Write(
                cancellationToken,
                shelf =>
                {
                    action(shelf);
                    return true;
                });
        }

        /// <summary>A stream's whole contents, read before the store is touched, as the server stages a body before it stores it.</summary>
        private static async Task<byte[]> ReadAllAsync(Stream content, CancellationToken cancellationToken)
        {
            using MemoryStream buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }

        /// <summary>
        /// Runs <paramref name="action"/>, and when it is refused removes the directories it created on the
        /// way, as the server's transaction rolls them back: a move or store creates its destination's
        /// directories before every rule about it is checked. Every other change an operation makes comes
        /// after its checks.
        /// </summary>
        private static T Refusable<T>(InMemoryShelf shelf, Func<InMemoryShelf, T> action)
        {
            int directories = shelf.Directories.Count;
            try
            {
                return action(shelf);
            }
            catch
            {
                shelf.Directories.RemoveRange(directories, shelf.Directories.Count - directories);
                throw;
            }
        }

        /// <summary>Stores a file as an upload does on the server: refuses up front, then replaces and creates what it needs.</summary>
        private ShelfFile Store(InMemoryShelf shelf, NormalizedUpload upload, byte[] bytes)
        {
            string normalizedPath = upload.Path;
            bool overwrite = upload.Overwrite;
            if (normalizedPath == ShelfPath.Root)
            {
                throw InMemoryErrors.Invalid("A file cannot be stored at the root itself; give it a name.");
            }

            shelf.RequireStore(normalizedPath, upload.Encrypted);
            InMemoryShelf.RequireAgeFile(upload.Encrypted, bytes, normalizedPath);

            DirectoryNode? existingDirectory = shelf.FindDirectory(ShelfPath.GetParent(normalizedPath));
            if (existingDirectory != null)
            {
                shelf.EnsureNameAvailable(existingDirectory.Id, ShelfPath.GetName(normalizedPath), normalizedPath, overwrite);
            }

            shelf.RequireRoomFor(bytes.LongLength);

            DateTimeOffset now = _store.Now;
            DirectoryNode directory = shelf.EnsureDirectory(ShelfPath.GetParent(normalizedPath), now);
            string name = ShelfPath.GetName(normalizedPath);
            FileNode? replaced = shelf.LiveFilesIn(directory.Id).FirstOrDefault(file => file.Name == name);
            if (replaced != null)
            {
                Trash(replaced, Guid.NewGuid(), now);
            }

            FileNode stored = new FileNode
            {
                Id = Guid.NewGuid(),
                DirectoryId = directory.Id,
                Name = name,
                ContentType = upload.ContentType,
                Content = bytes,
                Sha256 = Sha256Of(bytes),
                CreatedAt = now,
                UpdatedAt = now,
                Description = upload.Description ?? replaced?.Description,
                Encrypted = upload.Encrypted,
                Plugins = replaced == null
                    ? new Dictionary<string, PluginRow>(StringComparer.Ordinal)
                    : new Dictionary<string, PluginRow>(replaced.Plugins, StringComparer.Ordinal),
                Reactions = replaced == null ? new List<ReactionRow>() : new List<ReactionRow>(replaced.Reactions),
            };

            shelf.Files.Add(stored);
            return shelf.ToShelfFile(stored);
        }

        /// <summary>Whether <paramref name="path"/> belongs on a page after <paramref name="cursor"/>: the first page takes every path.</summary>
        private static bool IsAfter(string path, string? cursor)
        {
            return cursor == null || StoredOrder.Instance.Compare(path, cursor) > 0;
        }

        /// <summary>Whether a file meets every criterion of a normalized search but where it is, as the server's query decides.</summary>
        /// <remarks>
        /// No file here has metadata, which only the server reads, so a criterion about it matches none,
        /// and text matches no title or camera. Fields plugins declare in their documents about files are here.
        /// </remarks>
        private bool Matches(FileCriteria search, FileNode file)
        {
            return !search.AsksForMetadata()
                && (search.Text == null
                    || FileCriteria.Fold(file.Name).Contains(search.Text, StringComparison.Ordinal)
                    || (file.Description != null && FileCriteria.Fold(file.Description).Contains(search.Text, StringComparison.Ordinal))
                    || _store.Plugins.All.Any(plugin => plugin.Fields.Any(field => field.Searched
                        && (file.ValueOf(plugin, field)?.FoldedText()?.Contains(search.Text, StringComparison.Ordinal) ?? false))))
                && search.MatchesContentType(file.ContentType)
                && (search.MinSizeBytes == null || file.Content.LongLength >= search.MinSizeBytes)
                && (search.MaxSizeBytes == null || file.Content.LongLength <= search.MaxSizeBytes)
                && (search.CreatedFrom == null || file.CreatedAt >= search.CreatedFrom)
                && (search.CreatedBefore == null || file.CreatedAt < search.CreatedBefore)
                && (search.UpdatedFrom == null || file.UpdatedAt >= search.UpdatedFrom)
                && (search.UpdatedBefore == null || file.UpdatedAt < search.UpdatedBefore)
                && (search.Sha256 == null || file.Sha256 == search.Sha256)
                && (search.HasDescription == null || (file.Description != null) == search.HasDescription)
                && (search.Reaction == null || file.Reactions.Any(row => row.Reaction == search.Reaction))
                && (search.MyReaction == null || file.Reactions.Any(row => row.Reaction == search.MyReaction && row.UserId == _currentUserId));
        }

        private static void Trash(FileNode file, Guid deletionId, DateTimeOffset at)
        {
            file.DeletedAt = at;
            file.DeletionId = deletionId;
        }

        /// <summary>Refuses a move that would leave a path under the directory longer than <see cref="ShelfPath.MaxPathLength"/>.</summary>
        private static void EnsurePathsFit(InMemoryShelf shelf, DirectoryNode moved, string normalizedPath)
        {
            int prefix = shelf.PathOf(moved).Length;
            List<DirectoryNode> subtree = shelf.Descendants(moved).Prepend(moved).ToList();
            HashSet<Guid> subtreeIds = subtree.Select(node => node.Id).ToHashSet();
            IEnumerable<string> underneath = subtree.Select(shelf.PathOf)
                .Concat(shelf.Files.Where(file => subtreeIds.Contains(file.DirectoryId))
                    .Select(file => ShelfPath.Combine(shelf.PathOf(file.DirectoryId), file.Name)));

            if (underneath.Any(path => normalizedPath.Length + path.Length - prefix > ShelfPath.MaxPathLength))
            {
                throw InMemoryErrors.Invalid(
                    $"Moving to '{normalizedPath}' would make a path under it longer than {ShelfPath.MaxPathLength} characters.");
            }
        }

        private static IEnumerable<Guid> DeletionIds(InMemoryShelf shelf)
        {
            return shelf.Files.Select(file => file.DeletionId)
                .Concat(shelf.Directories.Select(directory => directory.DeletionId))
                .OfType<Guid>()
                .Distinct();
        }

        /// <summary>The directory a deletion was taken from and the name of what it took.</summary>
        private static (Guid ContainerId, string Name) TopOf(InMemoryShelf shelf, Guid deletionId)
        {
            List<DirectoryNode> directories = shelf.Directories.Where(directory => directory.DeletionId == deletionId).ToList();
            DirectoryNode? top = directories.FirstOrDefault(directory => !directories.Any(other => other.Id == directory.ParentId));
            if (top != null)
            {
                return (top.ParentId!.Value, top.Name);
            }

            FileNode file = shelf.Files.First(candidate => candidate.DeletionId == deletionId);
            return (file.DirectoryId, file.Name);
        }

        private TrashEntry ToTrashEntry(InMemoryShelf shelf, Guid deletionId)
        {
            (Guid containerId, string name) = TopOf(shelf, deletionId);
            List<FileNode> files = shelf.Files.Where(file => file.DeletionId == deletionId).ToList();
            DirectoryNode? topDirectory = shelf.Directories.FirstOrDefault(directory => directory.DeletionId == deletionId && directory.ParentId == containerId && directory.Name == name);
            DateTimeOffset deletedAt = topDirectory?.DeletedAt ?? files[0].DeletedAt!.Value;

            return new TrashEntry
            {
                DeletionId = deletionId,
                Kind = topDirectory != null ? TrashEntryKind.Directory : TrashEntryKind.File,
                EntryId = topDirectory?.Id ?? files[0].Id,
                Path = ShelfPath.Combine(shelf.PathOf(containerId), name),
                DeletedAt = deletedAt,
                PurgesAt = deletedAt + _store.RestoreWindow,
                FileCount = files.Count,
                SizeBytes = files.Sum(file => file.Content.LongLength),
            };
        }
    }
}
