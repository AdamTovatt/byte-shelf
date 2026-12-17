using System.Globalization;
using System.Text;
using ByteShelfCommon;

namespace ByteShelf.Tools
{
    /// <summary>How results read as text, the same in the terminal and in answers to an agent.</summary>
    internal static class TextFormat
    {
        private static readonly string[] SizeUnits = { "B", "KiB", "MiB", "GiB", "TiB" };

        public static string Size(long bytes)
        {
            double size = bytes;
            int unit = 0;
            while (size >= 1024 && unit < SizeUnits.Length - 1)
            {
                size /= 1024;
                unit++;
            }

            return unit == 0
                ? string.Create(CultureInfo.InvariantCulture, $"{bytes} B")
                : string.Create(CultureInfo.InvariantCulture, $"{size:0.#} {SizeUnits[unit]}");
        }

        public static string Time(DateTimeOffset instant)
        {
            return instant.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        }

        public static string Shelves(IReadOnlyList<ShelfInfo> shelves)
        {
            return shelves.Count == 0
                ? "No shelves."
                : Lines(shelves.Select(Shelf));
        }

        public static string Shelf(ShelfInfo shelf)
        {
            string quota = shelf.QuotaBytes is long limit ? $" of {Size(limit)}" : string.Empty;
            return $"{shelf.Name}  {Size(shelf.UsedBytes)}{quota} used  {shelf.FileCount} files";
        }

        public static string Listing(DirectoryListing listing)
        {
            StringBuilder text = new StringBuilder();
            text.Append(listing.Directory.Path).Append("  (")
                .Append(listing.Directories.Count).Append(" directories, ")
                .Append(listing.Files.Count).Append(" files)");
            if (listing.EncryptedBy is EncryptedFolder folder)
            {
                text.Append("  encrypted with the password of ").Append(folder.Directory.Path);
            }

            foreach (ListedDirectory listed in listing.Directories)
            {
                text.AppendLine().Append("  ").Append(listed.Directory.Name).Append("/  ")
                    .Append(Size(listed.SizeBytes)).Append(" in ").Append(CountOf(listed.FileCount, "file", "files"))
                    .Append(EncryptedMark(listed.Directory.Encrypted));
            }

            foreach (ShelfFile file in listing.Files)
            {
                text.AppendLine().Append("  ").Append(file.Name).Append("  ").Append(Size(file.SizeBytes)).Append("  ").Append(Time(file.UpdatedAt))
                    .Append(EncryptedMark(file.Encrypted)).Append(ReactionsMark(file));
            }

            return text.ToString();
        }

        /// <summary>What follows an encrypted entry on its line.</summary>
        private static string EncryptedMark(bool encrypted)
        {
            return encrypted ? "  (encrypted)" : string.Empty;
        }

        public static string File(ShelfFile file)
        {
            return Lines(FileLines(file));
        }

        /// <summary>
        /// The file or directory as get_info and stat show it: a file's record with who gave each of its reactions, what
        /// its contents say and the fields plugins declare.
        /// </summary>
        /// <param name="reactions">The file's reactions with who gave each; null to show only how many of each kind there are.</param>
        /// <param name="maxFieldText">The most characters a plugin's text is shown with, for a reader who pays for each; null for all.</param>
        public static string Info(Entry entry, FileMetadata? metadata, IReadOnlyList<GivenReaction>? reactions = null, int? maxFieldText = null)
        {
            return entry.File is ShelfFile file && metadata != null
                ? Lines(FileLines(file, reactions).Concat(MetadataLines(file, metadata)).Concat(PluginLines(metadata, maxFieldText)))
                : Entry(entry);
        }

        private static IEnumerable<string> MetadataLines(ShelfFile file, FileMetadata metadata)
        {
            if (metadata.ReadAt == null)
            {
                // An encrypted file's line already says why it has none.
                return file.Encrypted ? []
                    : metadata.Readable ? [Field("metadata", "none read from the contents yet")]
                    : [Field("metadata", "not read for this type of file")];
            }

            List<string> lines = new List<string>();
            if (metadata.TakenAt is DateTimeOffset takenAt)
            {
                lines.Add(Field("taken", Time(takenAt)));
            }

            if (metadata.Latitude is double latitude && metadata.Longitude is double longitude)
            {
                lines.Add(Field("position", string.Create(CultureInfo.InvariantCulture, $"{latitude:0.######}, {longitude:0.######}")));
            }

            if (metadata.DurationSeconds is double seconds)
            {
                lines.Add(Field("duration", Duration(seconds)));
            }

            if (metadata.PageCount is int pages)
            {
                lines.Add(Field("pages", pages.ToString(CultureInfo.InvariantCulture)));
            }

            if (metadata.Title != null)
            {
                lines.Add(Field("title", metadata.Title));
            }

            if (metadata.Camera != null)
            {
                lines.Add(Field("camera", metadata.Camera));
            }

            return lines;
        }

        /// <summary>Each plugin's declared fields that have a value, under its name and the id a filter names it by.</summary>
        private static IEnumerable<string> PluginLines(FileMetadata metadata, int? maxFieldText)
        {
            foreach ((string id, PluginFileDetails plugin) in metadata.Plugins.OrderBy(plugin => plugin.Key, StringComparer.Ordinal))
            {
                if (plugin.Fields.Count == 0)
                {
                    continue;
                }

                yield return $"{plugin.Name} ({id})";
                foreach (PluginFieldEntry field in plugin.Fields)
                {
                    string value = Cut(Value(field.Value), maxFieldText).ReplaceLineEndings(Environment.NewLine + "    ");
                    yield return $"  {field.Label} ({field.Name}): {value}";
                }
            }
        }

        private static string Value(PluginFieldValue value)
        {
            return value.Text
                ?? value.Number?.ToString("R", CultureInfo.InvariantCulture)
                ?? (value.Date is DateTimeOffset date ? Time(date) : value.Flag == true ? "yes" : "no");
        }

        private static string Cut(string text, int? length)
        {
            if (length is not int kept || text.Length <= kept)
            {
                return text;
            }

            // Not between the two halves of one character.
            int end = char.IsHighSurrogate(text[kept - 1]) ? kept - 1 : kept;
            return string.Create(CultureInfo.InvariantCulture, $"{text[..end]}… ({text.Length} characters in all)");
        }

        /// <summary>A length to play, such as <c>25:00:00</c>, <c>1:05:09</c> or <c>3:07</c>, rounded to the second.</summary>
        private static string Duration(double seconds)
        {
            TimeSpan duration = TimeSpan.FromSeconds(Math.Round(seconds));
            int hours = (int)duration.TotalHours;
            return hours >= 1
                ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{duration:mm\\:ss}")
                : duration.ToString(@"m\:ss", CultureInfo.InvariantCulture);
        }

        private static List<string> FileLines(ShelfFile file, IReadOnlyList<GivenReaction>? reactions = null)
        {
            List<string> lines = new List<string>
            {
                Field("path", file.Path),
                Field("id", file.Id.ToString("D")),
                Field("size", $"{file.SizeBytes} bytes ({Size(file.SizeBytes)})"),
                Field("type", file.ContentType),
                Field("sha256", file.Sha256),
                Field("created", Time(file.CreatedAt)),
                Field("updated", Time(file.UpdatedAt)),
            };

            if (file.Description != null)
            {
                lines.Add(Field("description", file.Description));
            }

            if (file.Encrypted)
            {
                lines.Add(Field("encrypted", "with a password, as an age file; size and sha256 are of the encrypted bytes"));
            }

            if (reactions is { Count: > 0 })
            {
                lines.Add(Field("reactions", string.Join(Environment.NewLine, WhoReacted(reactions))));
            }
            else if (reactions == null && file.Reactions is { Count: > 0 } counts)
            {
                lines.Add(Field("reactions", ReactionCounts(counts)));
            }

            return lines;
        }

        /// <summary>Every kind of reaction as it reads, in order, for a usage line or an error naming them.</summary>
        public static string ReactionKinds => string.Join(", ", FileReactions.All.Select(Reaction));

        /// <summary>A kind of reaction as it reads: its emoji and its name, such as <c>👀 toLookAt</c>.</summary>
        public static string Reaction(FileReaction reaction)
        {
            return $"{FileReactions.EmojiOf(reaction)} {FileReactions.NameOf(reaction)}";
        }

        /// <summary>Each kind given, as its emoji and how many gave it, marked when the reader did: <c>❤️ 2 (yours)  👍 1</c>.</summary>
        private static string ReactionCounts(IReadOnlyList<ReactionCount> counts)
        {
            return string.Join("  ", counts.Select(count => $"{FileReactions.EmojiOf(count.Reaction)} {count.Count}{(count.Mine ? " (yours)" : string.Empty)}"));
        }

        /// <summary>What follows a file on its line in a listing: its reactions' counts, or nothing for none.</summary>
        private static string ReactionsMark(ShelfFile file)
        {
            return file.Reactions is { Count: > 0 } counts ? "  " + ReactionCounts(counts) : string.Empty;
        }

        /// <summary>A line per kind given: the kind, then who gave it, oldest first, "you" for the reader and "a key" for a key not named to them.</summary>
        private static IEnumerable<string> WhoReacted(IReadOnlyList<GivenReaction> reactions)
        {
            return reactions
                .GroupBy(given => given.Reaction)
                .OrderBy(kind => kind.Key)
                .Select(kind => $"{Reaction(kind.Key)}  {string.Join(", ", kind.Select(Reactor))}");
        }

        private static string Reactor(GivenReaction given)
        {
            string name = given.ReactorName ?? (given.ReactorKind == ReactorKind.Key ? "a key" : "a user");
            return given.Mine ? $"{name} (you)" : name;
        }

        /// <summary>A labelled line of a record, its value starting in one column; a value's further lines start there too.</summary>
        private static string Field(string label, string value)
        {
            const int ValueColumn = 13;
            string indent = Environment.NewLine + new string(' ', ValueColumn);
            return label.PadRight(ValueColumn) + value.ReplaceLineEndings(indent);
        }

        /// <summary>What a folder transfer did, each file or folder it left out, and what stopped it early.</summary>
        /// <param name="verb">What was done, such as "Uploaded".</param>
        /// <param name="where">How the files relate to the target: "to" for a transfer, "under" for what was done in place.</param>
        public static string FolderTransfer(FolderTransferResult result, string verb, string where = "to")
        {
            string files = result.Files == 1 ? "1 file" : $"{result.Files} files";
            List<string> lines = new List<string> { $"{verb} {files} ({Size(result.Bytes)}) {where} {result.Target}." };
            if (result.LeftOut.Count > 0)
            {
                lines.Add(LeftOut(result) + ":");
                lines.AddRange(result.LeftOut.Select(failure => "  " + failure));
            }

            if (result.StoppedBy != null)
            {
                lines.Add(StoppedBy(result.StoppedBy));
            }

            return Lines(lines);
        }

        /// <summary>Why a folder transfer that did not reach everything failed, in one line.</summary>
        public static string FolderTransferFailure(FolderTransferResult result)
        {
            return result.StoppedBy != null ? StoppedBy(result.StoppedBy) : LeftOut(result) + ".";
        }

        private static string LeftOut(FolderTransferResult result)
        {
            return $"Left out {CountOf(result.LeftOut.Count, "file or folder", "files or folders")}";
        }

        private static string StoppedBy(Exception exception)
        {
            return $"Stopped before the end: {Failure.From(exception)!.Message}";
        }

        private static string CountOf(int count, string one, string many)
        {
            return count == 1 ? $"1 {one}" : $"{count} {many}";
        }

        /// <summary>A directory's tree, one entry per line by path (directories end in /), then <paramref name="more"/> of the cursor when a page follows.</summary>
        public static string Tree(DirectoryTree tree, Func<string, string> more)
        {
            List<string> lines = tree.InOrder()
                .Select(entry => entry.File == null
                    ? entry.Path + "/" + EncryptedMark(entry.Directory!.Encrypted)
                    : $"{entry.Path}  {Size(entry.File.SizeBytes)}{EncryptedMark(entry.File.Encrypted)}")
                .ToList();

            if (lines.Count == 0)
            {
                return "Nothing under it.";
            }

            return Lines(tree.NextCursor == null ? lines : lines.Append(more(tree.NextCursor)));
        }

        /// <summary>The link alone on its first line, for a script to take, then when it stops working and the id that revokes it.</summary>
        public static string Link(ShareLink link)
        {
            string opens = link.Entry == SharedEntryKind.Folder
                ? "Opens as a page to browse, view and download what is under the folder, but anything encrypted"
                : link.Opens == ShareOpens.Page ? "Opens as a page that shows the file, with a Download button" : "Opens as the file's contents";

            return Lines(new[] { link.Url, $"{opens}, for anyone who has it until {Time(link.ExpiresAt)}, unless revoked sooner: {RevokeHint(link.Id)}." });
        }

        public static string Link(UploadLink link)
        {
            string taken = link.Overwrite ? "A file already there is replaced." : "Refused if the path is taken by then.";
            return Lines(new[]
            {
                link.Url,
                $"Stores one file at {link.Path} for anyone who has it until {Time(link.ExpiresAt)}, unless revoked sooner: {RevokeHint(link.Id)}. {taken}",
                "Send a file with (curl -T sends its Content-Length, which the link needs):",
                $"curl -fsS -T <local file> '{link.Url}'",
            });
        }

        /// <summary>One line per link: its id, kind, file or place, who made it and when it runs out.</summary>
        public static string Links(IReadOnlyList<ShelfLink> links)
        {
            return links.Count == 0
                ? "No links."
                : Lines(links.Select(link => $"{link.Id:D}  {LinkReach(link)}  by {link.CreatedBy.Name}{(link.CreatedBy.IsCaller ? " (you)" : string.Empty)}  until {Time(link.ExpiresAt)}"));
        }

        /// <summary>
        /// What revokes a link sooner, after "unless revoked sooner: ". It names the id and no command, as
        /// the CLI (<c>byteshelf link revoke</c>) and the MCP tools (<c>revoke_link</c>) both print it.
        /// </summary>
        private static string RevokeHint(Guid linkId)
        {
            return $"its id is {linkId:D}";
        }

        private static string LinkReach(ShelfLink link)
        {
            return link switch
            {
                ShareLinkListing { Entry: SharedEntryKind.Folder } share => $"shares the folder {share.Path ?? "in the trash"} as a page",
                ShareLinkListing share => $"shares {share.Path ?? "a file in the trash"} as {(share.Opens == ShareOpens.Page ? "a page" : "the file")}",
                UploadLinkListing upload => $"stores {upload.Path}{(upload.Overwrite ? ", replacing a file there" : string.Empty)}",
                _ => throw new ArgumentOutOfRangeException(nameof(link), link.GetType().Name, "Not a kind of link."),
            };
        }

        /// <summary>One line per file found, then <paramref name="more"/> of the cursor when a page follows.</summary>
        public static string SearchResults(FileSearchResults results, Func<string, string> more)
        {
            if (results.Files.Count == 0)
            {
                return "No files found.";
            }

            IEnumerable<string> lines = results.Files.Select(file => $"{file.Path}  {Size(file.SizeBytes)}  {Time(file.UpdatedAt)}{EncryptedMark(file.Encrypted)}{ReactionsMark(file)}");
            return Lines(results.NextCursor == null ? lines : lines.Append(more(results.NextCursor)));
        }

        /// <summary>
        /// Each group of duplicates as a line saying how many copies hold how much, then its files'
        /// paths indented, and <paramref name="more"/> of the cursor when a page follows.
        /// </summary>
        public static string Duplicates(DuplicateSearchResults results, Func<string, string> more)
        {
            if (results.Groups.Count == 0)
            {
                return "No duplicates found.";
            }

            IEnumerable<string> lines = results.Groups.SelectMany(group => group.Files
                .Select(file => $"  {file.Path}")
                .Prepend($"{group.Files.Count} copies of {Size(group.SizeBytes)}, {Size(group.RepeatedBytes)} repeated  sha256 {group.Sha256}"));
            return Lines(results.NextCursor is DuplicateCursor next ? lines.Append(more(next.ToString())) : lines);
        }

        public static string Directory(ShelfDirectory directory)
        {
            string path = directory.Path == ShelfPath.Root ? ShelfPath.Root : directory.Path + ShelfPath.Separator;
            return $"{path}  (id {directory.Id:D}){EncryptedMark(directory.Encrypted)}";
        }

        public static string Entry(Entry entry)
        {
            return entry.File != null ? File(entry.File) : Directory(entry.Directory!);
        }

        public static string Stored(ShelfFile file)
        {
            return $"Stored {file.Path}  {Size(file.SizeBytes)}  sha256 {file.Sha256}";
        }

        /// <summary>A file saved to <paramref name="localPath"/>.</summary>
        public static string Saved(string localPath)
        {
            return $"Saved {localPath}";
        }

        public static string SavedEncrypted(string localPath)
        {
            return $"Saved {localPath}, encrypted as it is stored; --decrypt saves it decrypted, and age -d opens it too.";
        }

        /// <summary>A line per move of a batch, in order: where each entry went, or why it did not.</summary>
        public static string Moves(IReadOnlyList<EntryMoveResult> results)
        {
            return Lines(results.Select(result => result.Error != null
                ? $"Did not move {result.Path}: {Refusal(result.Error.Message, result.Error.Code)}"
                : $"Moved {result.Path} to {result.File?.Path ?? result.Directory!.Path}"));
        }

        /// <summary>A line per file of a batch of descriptions, in order: what changed, or why it did not.</summary>
        public static string Descriptions(IReadOnlyList<DescriptionResult> results)
        {
            return Lines(results.Select(result => result.Error != null
                ? $"Did not describe {result.Path}: {Refusal(result.Error.Message, result.Error.Code)}"
                : result.File!.Description == null ? $"Removed the description of {result.Path}" : $"Described {result.Path}"));
        }

        /// <summary>A line per file of a batch of one reaction given or taken back, in order: what changed, or why it did not.</summary>
        public static string Reactions(IReadOnlyList<ReactionResult> results, FileReaction reaction, bool given)
        {
            string done = given ? $"Gave {Reaction(reaction)} to" : $"Took back {Reaction(reaction)} from";
            return Lines(results.Select(result => result.Error != null
                ? $"Did not {(given ? "react to" : "take back the reaction to")} {result.Path}: {Refusal(result.Error.Message, result.Error.Code)}"
                : $"{done} {result.Path}{ReactionsMark(result.File!)}"));
        }

        /// <summary>How many items of a batch were refused, for a command that fails when any was.</summary>
        public static string Refused(int refused, int total)
        {
            return $"{refused} of {total} refused.";
        }

        /// <summary>A refusal as it reads to a person or an agent: the server's reason, then its code in parentheses.</summary>
        public static string Refusal(string message, string? code)
        {
            return $"{message} ({code ?? "error"})";
        }

        public static string Trashed(TrashEntry entry)
        {
            return $"Moved to the trash: {TrashEntry(entry)}";
        }

        public static string Restored => "Restored.";

        public static string Revoked => "Revoked the link.";

        public static string EmptiedTrash => "Emptied the trash.";

        public static string Trash(IReadOnlyList<TrashEntry> entries)
        {
            return entries.Count == 0
                ? "The trash is empty."
                : Lines(entries.Select(TrashEntry));
        }

        public static string TrashEntry(TrashEntry entry)
        {
            string what = entry.Kind == TrashEntryKind.Directory ? $"{entry.Path}/ ({entry.FileCount} files)" : entry.Path;
            return $"{entry.DeletionId:D}  {what}  {Size(entry.SizeBytes)}  deleted {Time(entry.DeletedAt)}, purged {Time(entry.PurgesAt)}";
        }

        public static string Users(IReadOnlyList<UserInfo> users)
        {
            return Lines(users.Select(User));
        }

        public static string User(UserInfo user)
        {
            string roles = user.Roles.Count == 0 ? string.Empty : $"  [{string.Join(", ", user.Roles)}]";
            return $"{user.Id:D}  {user.Email}  {user.DisplayName}{roles}";
        }

        public static string Grants(IReadOnlyList<ShelfAccessGrant> grants)
        {
            return grants.Count == 0
                ? "No one has been given access; admins reach every shelf."
                : Lines(grants.Select(Grant));
        }

        public static string Grant(ShelfAccessGrant grant)
        {
            return $"{grant.Email}  {PermissionNames.Of(grant.Permission)}  ({grant.DisplayName}, {grant.UserId:D})";
        }

        public static string Keys(IReadOnlyList<ShelfKeyInfo> keys)
        {
            return keys.Count == 0
                ? "No keys."
                : Lines(keys.Select(key => $"{key.Id:D}  {key.Name}  {KeyGrants(key.Grants)}  created {Time(key.CreatedAt)}"));
        }

        /// <summary>The shelves a key works on, each with its access: <c>docs read-write, backups add-only</c>.</summary>
        public static string KeyGrants(IReadOnlyList<ShelfKeyGrantInfo> grants)
        {
            return string.Join(", ", grants.Select(grant => $"{grant.ShelfName} {PermissionNames.Of(grant.Permission)}"));
        }

        public static string KeyGrant(ShelfKeyGrantInfo grant)
        {
            return $"{grant.ShelfName}  {PermissionNames.Of(grant.Permission)}  (key {grant.KeyId:D})";
        }

        public static string CreatedKey(CreatedShelfKey created)
        {
            return Lines(new[]
            {
                $"Created key '{created.Key.Name}' ({KeyGrants(created.Key.Grants)}, id {created.Key.Id:D}).",
                "Its secret is shown this once:",
                created.Secret,
            });
        }

        /// <summary>
        /// A server's part in replication: on a primary, each replica with how many changes it has yet
        /// to apply; on a replica, the primary it follows, how far it has got and when it last caught up.
        /// </summary>
        public static string Replication(ReplicationStatus status)
        {
            if (status.Source is ReplicationSourceInfo source)
            {
                List<string> lines = new List<string>
                {
                    $"A replica of {source.PrimaryUrl}, paired {Time(source.PairedAt)}; it refuses writes until promoted.",
                    source.Copying
                        ? "Taking a whole copy of the primary."
                        : $"Applied the primary's changes up to {source.AppliedSequence}.",
                    source.LastSyncedAt is DateTimeOffset synced ? $"Last caught up {Time(synced)}." : "Not caught up yet.",
                };

                if (source.LastError != null)
                {
                    lines.Add($"Last failed {(source.LastErrorAt is DateTimeOffset failed ? Time(failed) : "just now")}: {source.LastError}");
                }

                return Lines(lines);
            }

            return status.Replicas.Count == 0
                ? $"No replicas. Latest change {status.LatestSequence}."
                : Lines(status.Replicas
                    .Select(replica => $"{replica.Id:D}  {replica.Name}  {replica.ChangesBehind} changes behind, "
                        + (replica.LastSeenAt is DateTimeOffset seen ? $"last seen {Time(seen)}" : "not seen yet"))
                    .Prepend($"Latest change {status.LatestSequence}. Replicas:"));
        }

        /// <summary>A server that has just paired with a primary, and what that means for its users.</summary>
        public static string Followed(ReplicationStatus status)
        {
            return Lines(new[]
            {
                Replication(status),
                "It takes a whole copy of the primary, then follows its changes. The copy replaces this server's own users with the primary's: sign in with an account of the primary's from then on.",
            });
        }

        public static string ReplicaRemoved(ReplicaInfo replica)
        {
            return $"Removed the replica {replica.Name} ({replica.Id:D}); it can no longer read this server's changes.";
        }

        public static string PairingCode(PairingCodeResponse code)
        {
            return Lines(new[]
            {
                code.Code,
                $"Works once, until {Time(code.ExpiresAt)}, on a server without shelves that is to follow this one.",
            });
        }

        public static string Promoted(PromoteResponse promoted)
        {
            return promoted.PrimaryTold
                ? "Promoted: this server takes writes now, and its old primary no longer lists it."
                : "Promoted: this server takes writes now. Its old primary did not answer, so it lists this server until an admin there removes it.";
        }

        private static string Lines(IEnumerable<string> lines)
        {
            return string.Join(Environment.NewLine, lines);
        }
    }
}
