using System.ComponentModel;
using System.Net;
using System.Text;
using ByteShelfClient;
using ByteShelfCommon;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace ByteShelf.Tools.Mcp
{
    /// <summary>
    /// The MCP tools, one copy for both servers: <c>byteshelf --mcp</c> serves them over stdio, signed in
    /// as the CLI is, and the ByteShelf server at <c>/mcp</c> serves them to a shelf key, offering only
    /// those its <see cref="ToolNeedsAttribute"/> allows. They cover shelves, files, directories and the
    /// trash, answering in the CLI's words. Signing in and users, grants and keys stay on the command
    /// line, since they carry passwords and secrets an agent's transcript should not hold.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A failure becomes an <see cref="McpException"/>, which the SDK hands the model as the tool's
    /// error text, so an agent reads "not signed in" or the server's reason rather than a generic failure.
    /// </para>
    /// <para>
    /// Every tool working on one shelf takes <c>shelf</c> last and optional: left out, it is the one
    /// shelf the caller reaches, which is always so for a shelf key (<see cref="ShelfNameAsync"/>).
    /// </para>
    /// <para>
    /// How <c>download_file</c> answers inline (text, an image, a preview) stays with the tools: no other
    /// code answers that way.
    /// </para>
    /// </remarks>
    [McpServerToolType]
    internal sealed class ByteShelfMcpTools
    {
        /// <summary>The largest file download_file answers inline as text, and upload_file takes as text or base64.</summary>
        public const int MaxInlineBytes = 256 * 1024;

        /// <summary>The largest image download_file answers as an image the agent sees: as large as an agent file may be.</summary>
        public static readonly int MaxInlineImageBytes = (int)DerivedFileLimits.MaxBytesOf(DerivedKind.Agent);

        /// <summary>The image kinds download_file answers as images, as the descriptions and messages name them; <see cref="ImageTypeOf"/> recognises them.</summary>
        internal const string InlineImageKinds = "PNG, JPEG, GIF or WebP";

        /// <summary>The most characters of a plugin's text get_info shows.</summary>
        internal const int MaxFieldTextLength = 1000;

        internal const string DownloadFileName = "download_file";

        /// <summary>What download_file does wherever the tools run; <see cref="ToolInstructions.OtherFilesOn"/> adds what it does on one host.</summary>
        internal const string DownloadFileDescription = "Reads a file from a shelf: saved to localPath when given (into it when it is a directory); else answered here, as text when it is UTF-8 of at most 256 KiB, or as an image you can see when it is a " + InlineImageKinds + " of at most 1 MiB.";

        private const string ShelfDescription = "The shelf's name; leave it out only when you reach one shelf (list_shelves shows them).";

        // The criteria search_files and find_duplicates share (FileCriteria), described once for both.
        private const string UnderDescription = "The directory to search under; / (the default) for the whole shelf.";
        private const string TextDescription = "Text the file's name or description contains, ignoring case, or the title or camera its contents carry, or a field a plugin declares to be searched.";
        private const string ContentTypeDescription = "A media type such as application/pdf, or a family such as image/*.";
        private const string MinSizeDescription = "The fewest bytes.";
        private const string MaxSizeDescription = "The most bytes.";
        private const string CreatedFromDescription = "Stored at or after this ISO 8601 time.";
        private const string CreatedBeforeDescription = "Stored before this ISO 8601 time.";
        private const string UpdatedFromDescription = "Last changed at or after this ISO 8601 time.";
        private const string UpdatedBeforeDescription = "Last changed before this ISO 8601 time.";
        private const string Sha256Description = "The contents' SHA-256 in hex, to find copies of a file.";
        private const string HasDescriptionDescription = "true for only files that have a description, false for only those that have none (the files left to describe); leave it out for either.";
        private const string TakenFromDescription = "A photo or video taken at or after this ISO 8601 time, as its contents say.";
        private const string TakenBeforeDescription = "A photo or video taken before this ISO 8601 time.";
        private const string HasGpsDescription = "Only files whose contents carry a GPS position.";
        private const string MinDurationDescription = "The fewest seconds a video plays (read from QuickTime and MP4 files).";
        private const string MaxDurationDescription = "The most seconds a video plays (read from QuickTime and MP4 files).";
        private const string MinPageCountDescription = "The fewest pages a PDF has.";
        private const string MaxPageCountDescription = "The most pages a PDF has.";
        private const string PluginFieldsDescription = "What fields the server's plugins declare must meet, every one of them, each written as plugin.field (it has a value), !plugin.field (it has none), plugin.field~text (its text contains that, ignoring case), plugin.field=1..5 (a number between the two, both included; leave either out, or give one number), plugin.field=2026-01-01..2026-02-01 (an instant from one and before the other, each a UTC date or an ISO 8601 time with an offset) or plugin.field=true or =false (a flag). get_info shows the fields a file has.";
        private const string ReactionDescription = $"The reaction, by name: {ReactionNames.WithMeanings}.";
        private const string ReactionCriterionDescription = $"Only files anyone gave this reaction: {ReactionNames.All}.";
        private const string MyReactionCriterionDescription = $"Only files you gave this reaction: {ReactionNames.All}.";
        private const string AfterDescription = "The cursor a previous page ended with, for the next page.";

        /// <summary>Why a tool never reads an encrypted file's contents, after the file's path.</summary>
        internal const string EncryptedReason = "it is encrypted with a password, and passwords never go through tool calls; a person can open it in the web UI, or get it with 'byteshelf get <shelf>:<path> --decrypt'.";

        private static readonly EncryptedFiles NeverDecrypted = EncryptedFiles.LeftOut(EncryptedReason);

        /// <summary>The stored media types that say a file is one of <see cref="InlineImageKinds"/>, so a host without previews reads it up to <see cref="MaxInlineImageBytes"/>.</summary>
        private static readonly HashSet<string> InlineImageTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "image/png", "image/jpeg", "image/gif", "image/webp",
        };

        private readonly IShelfClientSource _clients;
        private readonly ToolHost _host;
        private readonly TimeProvider _timeProvider;

        public ByteShelfMcpTools(IShelfClientSource clients, ToolHost host, TimeProvider? timeProvider = null)
        {
            _clients = clients;
            _host = host;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        [McpServerTool(Name = "list_shelves", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("The shelves you can reach, each with its usage and quota. A shelf is one storage place with its own directories, made per purpose.")]
        public Task<string> ListShelvesAsync(CancellationToken cancellationToken)
        {
            return RunAsync(cancellationToken, async client => TextFormat.Shelves(await client.GetShelvesAsync(cancellationToken)));
        }

        [McpServerTool(Name = "shelf_info", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("One shelf's usage, quota and file count.")]
        public Task<string> ShelfInfoAsync(
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) => TextFormat.Shelf(await shelfClient.GetInfoAsync(cancellationToken)));
        }

        [McpServerTool(Name = "create_shelf", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Admin)]
        [Description("Creates a shelf (admins only). Names are 1 to 63 lowercase letters, digits, '-', '_' and '.'.")]
        public Task<string> CreateShelfAsync(
            [Description("The new shelf's name.")] string shelf,
            [Description("The most bytes it may hold; omit for no limit.")] long? quotaBytes = null,
            CancellationToken cancellationToken = default)
        {
            return RunAsync(cancellationToken, async client => TextFormat.Shelf(await client.CreateShelfAsync(shelf, quotaBytes, cancellationToken)));
        }

        [McpServerTool(Name = "list_directory", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("The directories and files in a directory on a shelf.")]
        public Task<string> ListDirectoryAsync(
            [Description("The directory's path, such as /invoices/2026; / for the shelf's root.")] string path = ShelfPath.Root,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) => TextFormat.Listing(await shelfClient.ListAsync(path, cancellationToken)));
        }

        [McpServerTool(Name = "get_info", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("A file's record (id, size, content type, SHA-256, times) with what its contents say (when a photo or video was taken, where, with what camera, how long it plays, a PDF's title and pages) and the fields the server's plugins keep about it, each with the plugin's id and the field's name a filter names them by and a long text cut short, or a directory's id.")]
        public Task<string> GetInfoAsync(
            [Description("The file's or directory's path.")] string path,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) =>
            {
                (Entry entry, FileMetadata? metadata, IReadOnlyList<GivenReaction>? reactions) = await Entries.GetInfoAsync(shelfClient, path, cancellationToken);
                return TextFormat.Info(entry, metadata, reactions, MaxFieldTextLength);
            });
        }

        [McpServerTool(Name = "upload_file", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Add)]
        [Description("Stores a file on a shelf, from a local file, from text, or from base64 contents given here; give exactly one. Missing directories are created. A path that is taken is refused unless overwrite is true (which needs write access), and then the old file goes to the trash.")]
        public Task<string> UploadFileAsync(
            [Description("Where to store it, such as /reports/q3.pdf; a path ending in / keeps the local file's name.")] string path,
            [Description("An absolute path to a local file to upload; only the byteshelf CLI's MCP server, on your own machine, can read one.")] string? localPath = null,
            [Description("Text to store, as UTF-8; at most 256 KiB.")] string? text = null,
            [Description("The contents as base64, for a binary file; at most 256 KiB once decoded.")] string? base64 = null,
            [Description("Replace a file already at the path.")] bool overwrite = false,
            [Description("The media type, such as application/pdf; by default from the file name's extension.")] string? contentType = null,
            [Description("What the file is, in up to 2000 characters, for people and for search_files to find it by.")] string? description = null,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, shelfName) =>
            {
                if (new[] { localPath, text, base64 }.Count(source => source != null) != 1)
                {
                    throw new UsageException("Give one of localPath, text or base64.");
                }

                ShelfLocation location = ShelfLocation.Of(shelfName, path);
                UploadOptions options = new UploadOptions { Overwrite = overwrite, ContentType = contentType, Description = description };
                if (localPath != null)
                {
                    return TextFormat.Stored(await Transfers.UploadFileAsync(shelfClient, Absolute(localPath), location, options, cancellationToken));
                }

                using MemoryStream content = new MemoryStream(text != null ? EncodeText(text) : DecodeBase64(base64!));
                return TextFormat.Stored(await Transfers.UploadStreamAsync(shelfClient, location, content, text != null ? "Text" : "base64", options, cancellationToken));
            });
        }

        // Not marked read-only, though the shelf does not change: a link hands the file to anyone who gets
        // it, so a host that runs read-only tools unasked should still ask before this one.
        [McpServerTool(Name = "share", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("Makes a link that shares a file or a folder with anyone who has it, without signing in, until it runs out or is revoked; the answer gives the link's id, which revokes it. A file's link opens as the file's contents by default, to fetch it (such as with curl), or as a page that shows it in ByteShelf's viewers with a Download button. A folder's link opens as a page where its holder browses, views and downloads what is under the folder each time, leaving out encrypted files and folders. It works only while you may still read the shelf. A file stored over the shared one is a new file the link does not reach; what is in the trash is not found by it until restored.")]
        public Task<string> ShareAsync(
            [Description("The file's or folder's path.")] string path,
            [Description("What the link opens as: file, the contents (a file's default), or page, a page to view and download it on (always for a folder).")] string? opens = null,
            [Description("How long the link works, in " + LinkLifetimes.Examples + "; 24h by default, at most 7d.")] string? expiresIn = null,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) => TextFormat.Link(
                await shelfClient.CreateShareLinkAsync(path, LinkOpens.Parse(opens), LinkLifetimes.ForShare(expiresIn), cancellationToken)));
        }

        [McpServerTool(Name = "create_upload_link", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Add)]
        [Description("Makes a link that stores one file at a path when anyone who has it PUTs the contents to it, without signing in, until it runs out or is revoked: for a file too large to pass through this conversation, or one a person or another program will send. Answers the link, its id, which revokes it, and a curl command that uses it. The link acts with your access, checked again each time it is used. A path that is taken is refused unless overwrite is true (which needs write access), and then the old file goes to the trash.")]
        public Task<string> CreateUploadLinkAsync(
            [Description("Where to store the file, its name included. Missing directories are created.")] string path,
            [Description("Replace a file already at the path.")] bool overwrite = false,
            [Description("The stored file's description, up to 2000 characters.")] string? description = null,
            [Description("How long the link works, in " + LinkLifetimes.Examples + "; 15m by default, at most 24h.")] string? expiresIn = null,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) =>
            {
                UploadLinkOptions options = new UploadLinkOptions { Overwrite = overwrite, Description = description, Lifetime = LinkLifetimes.ForUpload(expiresIn) };
                return TextFormat.Link(await shelfClient.CreateUploadLinkAsync(path, options, cancellationToken));
            });
        }

        [McpServerTool(Name = "list_links", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("The shelf's share and upload links that have not run out, newest first: each one's id, what it reads or stores, who made it and when it runs out. You see the links you made, or every one on the shelf if you may write there. Never their URLs.")]
        public Task<string> ListLinksAsync(
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) => TextFormat.Links(await shelfClient.GetLinksAsync(cancellationToken)));
        }

        // Read is all it needs: anyone may revoke the links they made. The server says whether this one is theirs.
        [McpServerTool(Name = "revoke_link", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("Ends a share or upload link by its id, as share, create_upload_link and list_links give it: nothing more is served through it. One you made, or any on the shelf if you may write there. To read a file once through a link, make it with share for a few minutes and revoke it after.")]
        public Task<string> RevokeLinkAsync(
            [Description("The link's id.")] Guid linkId,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) =>
            {
                await shelfClient.RevokeLinkAsync(linkId, cancellationToken);
                return TextFormat.Revoked;
            });
        }

        [McpServerTool(Name = "set_description", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Write)]
        [Description("Sets what files are, each in up to 2000 characters of free text, shown with the file and matched by search_files; up to 1000 files in one call. Give descriptions, each file with its own, or paths with one description for them all; a description left out or blank removes the file's. Each is applied on its own, in the order given; the answer has a line per file, done or refused with its reason.")]
        public Task<string> SetDescriptionAsync(
            [Description("Each file as {\"path\": its path, \"description\": its new description, left out to remove it}; one file is a list of one. Leave out paths and description with these.")] IReadOnlyList<DescriptionChange>? descriptions = null,
            [Description("Files that all get description.")] IReadOnlyList<string>? paths = null,
            [Description("The description for every file in paths; leave it out or blank to remove theirs.")] string? description = null,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            SetDescriptionsRequest request = new SetDescriptionsRequest { Descriptions = descriptions, Paths = paths, Description = description };
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) => TextFormat.Descriptions(await shelfClient.SetDescriptionsAsync(request, cancellationToken)));
        }

        [McpServerTool(Name = "react", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read, ChangesShelf = true)]
        [Description("Gives files a reaction as you, or takes yours back, to find them again with search_files (reaction, myReaction); up to 1000 files in one call. Reading a shelf is enough to react on it. Each file is applied on its own, in the order given; the answer has a line per file, done with the reactions it now has, or refused with its reason.")]
        public Task<string> ReactAsync(
            [Description("The files, by path.")] IReadOnlyList<string> paths,
            [Description(ReactionDescription)] string reaction,
            [Description("true to take your reaction back instead of giving it.")] bool takeBack = false,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) =>
            {
                FileReaction kind = ReactionNames.Parse(reaction);
                IReadOnlyList<ReactionResult> results = await shelfClient.SetReactionsAsync(SetReactionsRequest.ForPaths(paths, kind, given: !takeBack), cancellationToken);
                return TextFormat.Reactions(results, kind, given: !takeBack);
            });
        }

        [McpServerTool(Name = "search_files", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("Finds files on a shelf, under a directory at any depth, that meet every criterion given; none given lists every file. The taken, GPS, duration and page criteria ask what the server read from files' contents, which encrypted files never carry. Answers a page of paths by path order, with a cursor when more follow.")]
        public Task<string> SearchFilesAsync(
            [Description(UnderDescription)] string under = ShelfPath.Root,
            [Description(TextDescription)] string? text = null,
            [Description(ContentTypeDescription)] string? contentType = null,
            [Description(MinSizeDescription)] long? minSizeBytes = null,
            [Description(MaxSizeDescription)] long? maxSizeBytes = null,
            [Description(CreatedFromDescription)] DateTimeOffset? createdFrom = null,
            [Description(CreatedBeforeDescription)] DateTimeOffset? createdBefore = null,
            [Description(UpdatedFromDescription)] DateTimeOffset? updatedFrom = null,
            [Description(UpdatedBeforeDescription)] DateTimeOffset? updatedBefore = null,
            [Description(Sha256Description)] string? sha256 = null,
            [Description(HasDescriptionDescription)] bool? hasDescription = null,
            [Description(TakenFromDescription)] DateTimeOffset? takenFrom = null,
            [Description(TakenBeforeDescription)] DateTimeOffset? takenBefore = null,
            [Description(HasGpsDescription)] bool hasGps = false,
            [Description(MinDurationDescription)] double? minDurationSeconds = null,
            [Description(MaxDurationDescription)] double? maxDurationSeconds = null,
            [Description(MinPageCountDescription)] int? minPageCount = null,
            [Description(MaxPageCountDescription)] int? maxPageCount = null,
            [Description(PluginFieldsDescription)] string[]? pluginFields = null,
            [Description(ReactionCriterionDescription)] string? reaction = null,
            [Description(MyReactionCriterionDescription)] string? myReaction = null,
            [Description("Files per page, 1 to 1000; 100 by default.")] int? limit = null,
            [Description(AfterDescription)] string? after = null,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) =>
            {
                FileCriteria criteria = Criteria(
                    under: under,
                    text: text,
                    contentType: contentType,
                    minSizeBytes: minSizeBytes,
                    maxSizeBytes: maxSizeBytes,
                    createdFrom: createdFrom,
                    createdBefore: createdBefore,
                    updatedFrom: updatedFrom,
                    updatedBefore: updatedBefore,
                    sha256: sha256,
                    hasDescription: hasDescription,
                    takenFrom: takenFrom,
                    takenBefore: takenBefore,
                    hasGps: hasGps,
                    minDurationSeconds: minDurationSeconds,
                    maxDurationSeconds: maxDurationSeconds,
                    minPageCount: minPageCount,
                    maxPageCount: maxPageCount,
                    pluginFields: pluginFields,
                    reaction: reaction,
                    myReaction: myReaction);

                return TextFormat.SearchResults(
                    await shelfClient.SearchAsync(new FileSearch(criteria) { Limit = limit, After = after }, cancellationToken),
                    MoreAfter);
            });
        }

        [McpServerTool(Name = "find_duplicates", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("Finds files with exactly the same contents on a shelf, among the files under a directory at any depth that meet every criterion given; only files under it count. Answers groups of two or more, most repeated bytes first, each with its files' paths, a page at a time with a cursor when more follow. Encrypted and empty files are left out.")]
        public Task<string> FindDuplicatesAsync(
            [Description(UnderDescription)] string under = ShelfPath.Root,
            [Description(TextDescription)] string? text = null,
            [Description(ContentTypeDescription)] string? contentType = null,
            [Description(MinSizeDescription)] long? minSizeBytes = null,
            [Description(MaxSizeDescription)] long? maxSizeBytes = null,
            [Description(CreatedFromDescription)] DateTimeOffset? createdFrom = null,
            [Description(CreatedBeforeDescription)] DateTimeOffset? createdBefore = null,
            [Description(UpdatedFromDescription)] DateTimeOffset? updatedFrom = null,
            [Description(UpdatedBeforeDescription)] DateTimeOffset? updatedBefore = null,
            [Description(Sha256Description)] string? sha256 = null,
            [Description(HasDescriptionDescription)] bool? hasDescription = null,
            [Description(TakenFromDescription)] DateTimeOffset? takenFrom = null,
            [Description(TakenBeforeDescription)] DateTimeOffset? takenBefore = null,
            [Description(HasGpsDescription)] bool hasGps = false,
            [Description(MinDurationDescription)] double? minDurationSeconds = null,
            [Description(MaxDurationDescription)] double? maxDurationSeconds = null,
            [Description(MinPageCountDescription)] int? minPageCount = null,
            [Description(MaxPageCountDescription)] int? maxPageCount = null,
            [Description(PluginFieldsDescription)] string[]? pluginFields = null,
            [Description(ReactionCriterionDescription)] string? reaction = null,
            [Description(MyReactionCriterionDescription)] string? myReaction = null,
            [Description("Groups per page, 1 to 1000; 100 by default.")] int? limit = null,
            [Description(AfterDescription)] string? after = null,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) =>
            {
                FileCriteria criteria = Criteria(
                    under: under,
                    text: text,
                    contentType: contentType,
                    minSizeBytes: minSizeBytes,
                    maxSizeBytes: maxSizeBytes,
                    createdFrom: createdFrom,
                    createdBefore: createdBefore,
                    updatedFrom: updatedFrom,
                    updatedBefore: updatedBefore,
                    sha256: sha256,
                    hasDescription: hasDescription,
                    takenFrom: takenFrom,
                    takenBefore: takenBefore,
                    hasGps: hasGps,
                    minDurationSeconds: minDurationSeconds,
                    maxDurationSeconds: maxDurationSeconds,
                    minPageCount: minPageCount,
                    maxPageCount: maxPageCount,
                    pluginFields: pluginFields,
                    reaction: reaction,
                    myReaction: myReaction);

                return TextFormat.Duplicates(
                    await shelfClient.FindDuplicatesAsync(new DuplicateSearch(criteria) { Limit = limit, After = after == null ? null : DuplicateCursor.Parse(after) }, cancellationToken),
                    MoreAfter);
            });
        }

        /// <summary>The criteria search_files and find_duplicates both take, from their parameters.</summary>
        /// <exception cref="ArgumentException">One of <paramref name="pluginFields"/> is no filter on a plugin's field.</exception>
        private static FileCriteria Criteria(
            string under,
            string? text,
            string? contentType,
            long? minSizeBytes,
            long? maxSizeBytes,
            DateTimeOffset? createdFrom,
            DateTimeOffset? createdBefore,
            DateTimeOffset? updatedFrom,
            DateTimeOffset? updatedBefore,
            string? sha256,
            bool? hasDescription,
            DateTimeOffset? takenFrom,
            DateTimeOffset? takenBefore,
            bool hasGps,
            double? minDurationSeconds,
            double? maxDurationSeconds,
            int? minPageCount,
            int? maxPageCount,
            string[]? pluginFields,
            string? reaction,
            string? myReaction)
        {
            return new FileCriteria
            {
                Under = under,
                Text = text,
                ContentType = contentType,
                MinSizeBytes = minSizeBytes,
                MaxSizeBytes = maxSizeBytes,
                CreatedFrom = createdFrom,
                CreatedBefore = createdBefore,
                UpdatedFrom = updatedFrom,
                UpdatedBefore = updatedBefore,
                Sha256 = sha256,
                HasDescription = hasDescription,
                TakenFrom = takenFrom,
                TakenBefore = takenBefore,
                HasGps = hasGps,
                MinDurationSeconds = minDurationSeconds,
                MaxDurationSeconds = maxDurationSeconds,
                MinPageCount = minPageCount,
                MaxPageCount = maxPageCount,
                PluginFields = (pluginFields ?? []).Select(PluginFieldFilter.Parse).ToList(),
                Reaction = reaction is string anyones ? ReactionNames.Parse(anyones) : null,
                MyReaction = myReaction is string yours ? ReactionNames.Parse(yours) : null,
            };
        }

        [McpServerTool(Name = DownloadFileName, ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description(DownloadFileDescription)]
        public Task<IEnumerable<ContentBlock>> DownloadFileAsync(
            [Description("The file's path.")] string path,
            [Description("An absolute path to save it to; omit to have it answered here. Only the byteshelf CLI's MCP server, on your own machine, can save one.")] string? localPath = null,
            [Description("Replace a local file already there.")] bool overwrite = false,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) =>
            {
                ShelfFile file = await shelfClient.GetFileAsync(path, cancellationToken);
                if (file.Encrypted)
                {
                    throw new McpException($"{file.Path}: {EncryptedReason}");
                }

                return localPath == null
                    ? await ReadInlineAsync(FileSource.Live(shelfClient), file, WhereToGetIt(), cancellationToken)
                    : new ContentBlock[] { Text(TextFormat.Saved(await Transfers.DownloadToFileAsync(FileSource.Live(shelfClient), file, Absolute(localPath), overwrite, NeverDecrypted, cancellationToken))) };
            });
        }

        [McpServerTool(Name = "list_tree", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("Everything under a directory on a shelf, at any depth or down to depth levels: one line per directory (ending in /) and file (with its size), by path, a page at a time with a cursor when more follow.")]
        public Task<string> ListTreeAsync(
            [Description("The directory's path; / (the default) for the whole shelf.")] string path = ShelfPath.Root,
            [Description("How many levels down to list: 1 is what the directory holds directly; omit for every level.")] int? depth = null,
            [Description("Entries per page, 1 to 1000; 100 by default.")] int? limit = null,
            [Description("The cursor a previous page ended with, for the page after it.")] string? after = null,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            TreeQuery query = new TreeQuery { Under = path, Depth = depth, Limit = limit, After = after };
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) => TextFormat.Tree(
                await shelfClient.ListTreeAsync(query, cancellationToken),
                MoreAfter));
        }

        [McpServerTool(Name = "upload_folder", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Add, LocalFilesOnly = true)]
        [Description("Stores a local folder and everything in it on a shelf, keeping its structure and empty folders; symbolic links are not followed. A file whose path is taken is left out and reported unless overwrite is true, and then the old file goes to the trash.")]
        public Task<string> UploadFolderAsync(
            [Description("The directory to store it as, such as /projects/site; a path ending in / keeps the local folder's name.")] string path,
            [Description("An absolute path to the local folder.")] string localPath,
            [Description("Replace files already at their paths.")] bool overwrite = false,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, shelfName) =>
            {
                ShelfLocation location = ShelfLocation.Of(shelfName, path);
                return FolderAnswer(await FolderTransfers.UploadAsync(shelfClient, Absolute(localPath), location, overwrite, cancellationToken), "Uploaded");
            });
        }

        [McpServerTool(Name = "download_directory", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read, LocalFilesOnly = true)]
        [Description("Saves a directory from a shelf and everything under it as a local folder, keeping its structure and empty directories. A local file already there is left out and reported unless overwrite is true.")]
        public Task<string> DownloadDirectoryAsync(
            [Description("The directory's path; / for the whole shelf.")] string path,
            [Description("An absolute local path: a folder that exists gets the directory inside it under its own name, as download_file does with a file; any other path becomes the folder.")] string localPath,
            [Description("Replace local files already there.")] bool overwrite = false,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, shelfName) =>
            {
                ShelfLocation location = ShelfLocation.Of(shelfName, path);
                return FolderAnswer(await FolderTransfers.DownloadAsync(shelfClient, location, Absolute(localPath), overwrite, NeverDecrypted, cancellationToken), "Saved");
            });
        }

        /// <summary>
        /// What a folder transfer did. One that stopped early is an error, still saying what it did first;
        /// one that left some entries out answers which, since the rest did move.
        /// </summary>
        private static string FolderAnswer(FolderTransferResult result, string verb)
        {
            string answer = TextFormat.FolderTransfer(result, verb);
            return result.StoppedBy == null ? answer : throw new McpException(answer, result.StoppedBy);
        }

        private static string MoreAfter(string cursor)
        {
            return $"More follow: call again with after = {cursor}";
        }

        [McpServerTool(Name = "create_directory", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Add)]
        [Description("Creates a directory on a shelf, with any missing parents; an existing one is answered as it is.")]
        public Task<string> CreateDirectoryAsync(
            [Description("The directory's path.")] string path,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) => TextFormat.Directory(await shelfClient.CreateDirectoryAsync(path, cancellationToken)));
        }

        [McpServerTool(Name = "move", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Write)]
        [Description("Moves or renames files and directories (each with everything in it) within a shelf, up to 1000 in one call: give moves, each with its own new path, or paths with intoDirectory to move them all into one directory keeping their names. Each is applied on its own, in the order given, so a later one may use a path an earlier one made; the answer has a line per item, moved or refused with its reason, and a refused one undoes nothing. Never overwrites; missing parent directories are created.")]
        public Task<string> MoveAsync(
            [Description("Each move as {\"path\": the current path, \"toPath\": the new path}; one move is a list of one. Leave out paths and intoDirectory with these.")] IReadOnlyList<EntryMove>? moves = null,
            [Description("Files and directories to move into intoDirectory, each keeping its name.")] IReadOnlyList<string>? paths = null,
            [Description("The directory paths move into, such as /archive; created if missing.")] string? intoDirectory = null,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            MoveEntriesRequest request = new MoveEntriesRequest { Moves = moves, Paths = paths, IntoDirectory = intoDirectory };
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) => TextFormat.Moves(await shelfClient.MoveAsync(request, cancellationToken)));
        }

        [McpServerTool(Name = "delete", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Write)]
        [Description("Moves a file, or a directory with everything in it, to the shelf's trash, restorable with restore until the restore window passes.")]
        public Task<string> DeleteAsync(
            [Description("The file's or directory's path.")] string path,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) => TextFormat.Trashed(await Entries.DeleteAsync(shelfClient, path, cancellationToken)));
        }

        [McpServerTool(Name = "list_trash", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("What a shelf's trash holds: each deletion's id, path, size, and when it will be purged.")]
        public Task<string> ListTrashAsync(
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) => TextFormat.Trash(await shelfClient.GetTrashAsync(cancellationToken)));
        }

        [McpServerTool(Name = "restore", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Write)]
        [Description("Puts back everything one deletion took, where it was. Refused when its name has been taken meanwhile or its directory is itself in the trash.")]
        public Task<string> RestoreAsync(
            [Description("The deletion's id, as list_trash shows it.")] Guid deletionId,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) =>
            {
                await shelfClient.RestoreAsync(deletionId, cancellationToken);
                return TextFormat.Restored;
            });
        }

        [McpServerTool(Name = "download_deleted", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Read)]
        [Description("Reads what one deletion in the trash took, without restoring it; a replica answers it too, for a file purged on its primary that is still in the replica's trash. A file is read as download_file reads one: saved to localPath, or answered here. A directory is saved whole to localPath, keeping the paths it had; without localPath what it holds is listed, a page at a time, and path reads one file or directory of it.")]
        public Task<IEnumerable<ContentBlock>> DownloadDeletedAsync(
            [Description("The deletion's id, as list_trash shows it.")] Guid deletionId,
            [Description("The path a file or directory the deletion took had, to read just that; omit for what the deletion took.")] string? path = null,
            [Description("An absolute local path to save it to; omit to have a file answered here. Only the byteshelf CLI's MCP server, on your own machine, can save.")] string? localPath = null,
            [Description("Replace local files already there.")] bool overwrite = false,
            [Description("For a directory's listing: the cursor of the page before.")] string? after = null,
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, shelfName) =>
            {
                Entry entry = (await Entries.GetDeletedAsync(shelfClient, deletionId, path, cancellationToken)).Entry;
                if (entry.File is not ShelfFile file)
                {
                    if (localPath != null)
                    {
                        FolderTransferResult saved = await FolderTransfers.DownloadDeletionAsync(shelfClient, deletionId, entry.Path, Absolute(localPath), overwrite, NeverDecrypted, cancellationToken);
                        return new ContentBlock[] { Text(FolderAnswer(saved, "Saved")) };
                    }

                    DirectoryTree page = (await shelfClient.ListDeletionAsync(deletionId, entry.Path, after, cancellationToken: cancellationToken)).Tree;
                    return new ContentBlock[] { Text($"'{entry.Path}' was a directory: give path to read one file it took, or localPath to save it whole.{Environment.NewLine}{TextFormat.Tree(page, MoreAfter)}") };
                }

                if (file.Encrypted)
                {
                    throw new McpException($"{file.Path}: it is encrypted with a password, and passwords never go through tool calls; a person can get it with: byteshelf get-deleted {shelfName} {deletionId:D} --path '{file.Path}' --decrypt");
                }

                FileSource source = FileSource.Deleted(shelfClient, deletionId);
                return localPath == null
                    ? await ReadInlineAsync(source, file, WhereToGetDeleted(shelfName, deletionId, file), cancellationToken)
                    : new ContentBlock[] { Text(TextFormat.Saved(await Transfers.DownloadToFileAsync(source, file, Absolute(localPath), overwrite, NeverDecrypted, cancellationToken))) };
            });
        }

        [McpServerTool(Name = "empty_trash", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [ToolNeeds(ToolNeed.Write)]
        [Description("Deletes everything in a shelf's trash for good. It cannot be restored afterwards.")]
        public Task<string> EmptyTrashAsync(
            [Description(ShelfDescription)] string? shelf = null,
            CancellationToken cancellationToken = default)
        {
            return RunOnShelfAsync(shelf, cancellationToken, async (shelfClient, _) =>
            {
                await shelfClient.EmptyTrashAsync(cancellationToken);
                return TextFormat.EmptiedTrash;
            });
        }

        /// <summary>
        /// A file answered in the call: an image the model can see when its bytes are one of
        /// <see cref="InlineImageKinds"/> within <see cref="MaxInlineImageBytes"/>, else its text when it
        /// is UTF-8 within <see cref="MaxInlineBytes"/>, else, where the host has one made of its type
        /// (<see cref="ToolHost.PreviewedTypes"/>), a preview of it (<see cref="AgentPreviews"/>) with where to get the whole
        /// file. The image's type is the one its bytes carry, never the stored one, which is only what
        /// the uploader said: a model refuses an image that does not decode as its stated type.
        /// </summary>
        /// <param name="source">What to read it from.</param>
        /// <param name="file">The file.</param>
        /// <param name="whereToGetIt">How to get the whole file instead, which a refusal and a preview say.</param>
        /// <param name="cancellationToken">Cancels the read.</param>
        /// <exception cref="UsageException">It is larger than that, or neither an image nor text; the message says where to get it instead.</exception>
        private async Task<IEnumerable<ContentBlock>> ReadInlineAsync(FileSource source, ShelfFile file, string whereToGetIt, CancellationToken cancellationToken)
        {
            string path = file.Path;
            string mediaType = ContentTypes.MediaTypeOf(file.ContentType);
            bool isInlineImage = InlineImageTypes.Contains(mediaType);
            long maxBytes = isInlineImage ? MaxInlineImageBytes : MaxInlineBytes;
            string reason;
            if (file.SizeBytes > maxBytes)
            {
                reason = $"{path} is {TextFormat.Size(file.SizeBytes)}, more than the {TextFormat.Size(maxBytes)} answered here{(isInlineImage ? " as an image" : string.Empty)}";
            }
            else
            {
                byte[] content = await Transfers.ReadAllAsync(source, file, cancellationToken);
                if (ImageTypeOf(content) is string imageType)
                {
                    return new ContentBlock[] { ImageContentBlock.FromBytes(content, imageType), Text($"{path} ({imageType}, {TextFormat.Size(content.Length)})") };
                }

                if (content.Length <= MaxInlineBytes && Utf8TextOf(content) is string text)
                {
                    return new ContentBlock[] { Text(text) };
                }

                reason = content.Length > MaxInlineBytes
                    ? $"{path} is not a {InlineImageKinds} image, and at {TextFormat.Size(content.Length)} it is more than the {TextFormat.Size(MaxInlineBytes)} answered here as text"
                    : $"{path} is neither UTF-8 text nor a {InlineImageKinds} image";
            }

            if (_host.ShowsPreviewOf(mediaType))
            {
                return await PreviewAsync(source, file, whereToGetIt, cancellationToken);
            }

            throw NotAnsweredInline(
                _host.ReachesLocalFiles || !mediaType.StartsWith("image/", StringComparison.Ordinal) ? reason : $"{reason}, and this server has no plugin that makes a preview of {mediaType}",
                whereToGetIt);
        }

        /// <summary>A preview of <paramref name="file"/>, with where to get it whole.</summary>
        /// <exception cref="UsageException">There is none, or it is still being made; the message says which, and where to get the file.</exception>
        private async Task<IEnumerable<ContentBlock>> PreviewAsync(FileSource source, ShelfFile file, string whereToGetIt, CancellationToken cancellationToken)
        {
            byte[]? preview;
            try
            {
                preview = await AgentPreviews.ReadAsync(source, file, _timeProvider, cancellationToken);
            }
            catch (TimeoutException)
            {
                throw new UsageException($"A preview of {file.Path} is still being made: call again in a while, or {whereToGetIt}.");
            }
            catch (ByteShelfException exception) when (exception.StatusCode == HttpStatusCode.InternalServerError)
            {
                // Why the plugin could not run is in the server's log.
                throw NotAnsweredInline($"the server failed to make a preview of {file.Path}", whereToGetIt);
            }
            catch (ByteShelfException exception) when (exception.StatusCode == HttpStatusCode.InsufficientStorage)
            {
                throw NotAnsweredInline($"a shelf that holds the contents of {file.Path} has no room in its quota for a preview of it", whereToGetIt);
            }

            if (preview == null)
            {
                throw NotAnsweredInline($"no preview could be made of {file.Path} ({file.ContentType})", whereToGetIt);
            }

            return preview.Length <= MaxInlineImageBytes && ImageTypeOf(preview) is string imageType
                ? new ContentBlock[] { ImageContentBlock.FromBytes(preview, imageType), Text($"{file.Path} is {file.ContentType} of {TextFormat.Size(file.SizeBytes)}; this is a preview of it. For the whole file, {whereToGetIt}.") }
                : throw NotAnsweredInline($"the preview made of {file.Path} is no image these tools can answer", whereToGetIt);
        }

        private static string? Utf8TextOf(byte[] content)
        {
            try
            {
                return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(content);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        /// <summary>The media type of <paramref name="content"/> when its first bytes are the signature of one of <see cref="InlineImageKinds"/>; else null.</summary>
        internal static string? ImageTypeOf(ReadOnlySpan<byte> content)
        {
            if (content.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            {
                return "image/png";
            }

            if (content.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }))
            {
                return "image/jpeg";
            }

            if (content.StartsWith("GIF87a"u8) || content.StartsWith("GIF89a"u8))
            {
                return "image/gif";
            }

            // RIFF, the chunk's four-byte length, then WEBP.
            return content.Length >= 12 && content.StartsWith("RIFF"u8) && content.Slice(8, 4).SequenceEqual("WEBP"u8) ? "image/webp" : null;
        }

        /// <summary>A file that cannot be answered here, saying <paramref name="whereToGetIt"/>.</summary>
        private static UsageException NotAnsweredInline(string reason, string whereToGetIt)
        {
            return new UsageException($"{reason}; {whereToGetIt}.");
        }

        /// <summary>How to get a live file whole that is not answered here whole: a share link, or a local file where there is one.</summary>
        private string WhereToGetIt()
        {
            return _host.ReachesLocalFiles
                ? "save it to a local file with localPath, or make a link with share"
                : "make a link to it with share and fetch it from there, such as with curl";
        }

        /// <summary>How to get a file in the trash whole: a local file where there is one; no link reaches the trash.</summary>
        private string WhereToGetDeleted(string shelf, Guid deletionId, ShelfFile file)
        {
            return _host.ReachesLocalFiles
                ? "save it to a local file with localPath"
                : $"restore it and make a link with share, or a person can save it with: byteshelf get-deleted {shelf} {deletionId:D} --path '{file.Path}'";
        }

        private static TextContentBlock Text(string text)
        {
            return new TextContentBlock { Text = text };
        }

        /// <summary>
        /// <paramref name="text"/> as UTF-8. Capped, as base64 is, at what an agent can sensibly carry in
        /// its own context; anything larger is for a local file or the API.
        /// </summary>
        /// <exception cref="UsageException">It holds more than <see cref="MaxInlineBytes"/>.</exception>
        private byte[] EncodeText(string text)
        {
            return Encoding.UTF8.GetByteCount(text) <= MaxInlineBytes ? Encoding.UTF8.GetBytes(text) : throw TooLarge("text");
        }

        /// <summary>
        /// The bytes <paramref name="base64"/> holds, capped as <see cref="EncodeText"/> is. A string past
        /// twice the cap is refused before decoding: base64 of the cap is 4/3 of it, so twice still
        /// leaves room for line breaks.
        /// </summary>
        /// <exception cref="UsageException">It is not base64, or holds more than <see cref="MaxInlineBytes"/>.</exception>
        private byte[] DecodeBase64(string base64)
        {
            if (base64.Length > 2 * MaxInlineBytes)
            {
                throw TooLarge("base64");
            }

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(base64);
            }
            catch (FormatException)
            {
                throw new UsageException("base64 is not valid base64.");
            }

            return bytes.Length <= MaxInlineBytes ? bytes : throw TooLarge("base64");
        }

        private UsageException TooLarge(string parameter)
        {
            string larger = _host.ReachesLocalFiles
                ? "give a larger file as localPath"
                : "store a larger file with the byteshelf CLI or the API";
            return new UsageException($"{parameter} holds more than the {TextFormat.Size(MaxInlineBytes)} a call takes; {larger}.");
        }

        /// <summary>
        /// <paramref name="localPath"/> when it is absolute and these tools run where the agent's files
        /// are. A relative one would be taken from the MCP server's working folder, which is not the
        /// agent's, and on the ByteShelf server no local path is the agent's.
        /// </summary>
        /// <exception cref="UsageException">It is relative, or the tools run on the ByteShelf server.</exception>
        private string Absolute(string localPath)
        {
            if (!_host.ReachesLocalFiles)
            {
                throw new UsageException("This MCP server runs on the ByteShelf server, which cannot reach your files: give the contents as text or base64, or use the byteshelf CLI's MCP server (byteshelf --mcp) on your own machine.");
            }

            return Path.IsPathFullyQualified(localPath)
                ? localPath
                : throw new UsageException($"'{localPath}' is relative; give an absolute local path.");
        }

        /// <summary>
        /// The shelf a call works on: <paramref name="shelf"/> when given and not blank, else the one shelf the caller
        /// reaches, so an agent whose key reaches one never has to name it.
        /// </summary>
        /// <exception cref="UsageException">It is left out and the caller reaches no shelf, or several.</exception>
        private static async Task<string> ShelfNameAsync(IByteShelfClient client, string? shelf, CancellationToken cancellationToken)
        {
            // Blank counts as left out: agents often send "" for an argument they mean to leave out.
            if (!string.IsNullOrWhiteSpace(shelf))
            {
                return shelf;
            }

            IReadOnlyList<ShelfInfo> shelves = await client.GetShelvesAsync(cancellationToken);
            return shelves.Count switch
            {
                1 => shelves[0].Name,
                0 => throw new UsageException("You reach no shelf, so there is none to work on."),
                _ => throw new UsageException($"Name the shelf: you reach {string.Join(", ", shelves.Select(info => info.Name))}."),
            };
        }

        private Task<T> RunOnShelfAsync<T>(string? shelf, CancellationToken cancellationToken, Func<IShelfClient, string, Task<T>> action)
        {
            return RunAsync(cancellationToken, async client =>
            {
                string name = await ShelfNameAsync(client, shelf, cancellationToken);
                return await action(client.Shelf(name), name);
            });
        }

        private async Task<T> RunAsync<T>(CancellationToken cancellationToken, Func<IByteShelfClient, Task<T>> action)
        {
            try
            {
                return await action(await _clients.OpenAsync(cancellationToken));
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && Failure.From(exception) is Failure failure)
            {
                throw new McpException(failure.Message, exception);
            }
        }
    }
}
