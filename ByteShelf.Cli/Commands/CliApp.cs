using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ByteShelf.Cli.Connection;
using ByteShelf.Tools;
using ByteShelfClient;
using ByteShelfClient.Encryption;
using ByteShelfCommon;
using ByteShelfCommon.Serialization;

namespace ByteShelf.Cli.Commands
{
    /// <summary>Runs one <c>byteshelf</c> command line and answers its exit code.</summary>
    internal sealed class CliApp
    {
        public const int Succeeded = 0;
        public const int Failed = 1;
        public const int Misused = 2;
        public const int Interrupted = 130;

        private const int UsageColumn = 40;

        /// <summary>Where else a password to encrypt or decrypt with comes from.</summary>
        private const string OrPasswordFile = " or in a file with --password-file";

        /// <summary>The usage of find and find-duplicates: the criteria <see cref="Criteria"/> reads, then the paging.</summary>
        private const string CriteriaUsage = "<shelf>[:<path>] [<text>] [--type <content-type>|'<type>/*'] [--min-size <bytes>] [--max-size <bytes>] [--created-from <time>] [--created-before <time>] [--updated-from <time>] [--updated-before <time>] [--sha256 <hex>] [--has-description|--no-description] [--taken-from <time>] [--taken-before <time>] [--has-gps] [--min-duration <seconds>] [--max-duration <seconds>] [--min-pages <n>] [--max-pages <n>] [--plugin-field <filter>...] [--reaction <reaction>] [--my-reaction <reaction>] [--limit <n>] [--after <cursor>]";

        private readonly IClientSource _clients;
        private readonly Terminal _terminal;
        private readonly int _encryptionWorkFactor;
        private readonly IReadOnlyList<Command> _commands;
        private bool _json;

        /// <summary>The CLI as it runs: it encrypts at age's default work factor.</summary>
        public CliApp(IClientSource clients, Terminal terminal)
            : this(clients, terminal, AgeEncryption.DefaultWorkFactor)
        {
        }

        /// <param name="encryptionWorkFactor">The scrypt work factor it encrypts with; only tests give a lower one, to run fast.</param>
        internal CliApp(IClientSource clients, Terminal terminal, int encryptionWorkFactor)
        {
            _clients = clients;
            _terminal = terminal;
            _encryptionWorkFactor = encryptionWorkFactor;
            _commands = new[]
            {
                new Command(Section.SigningIn, "login", "<server-url> --email <email> | --key", "sign in as a user, or with a shelf key; the password or key is read from the terminal or stdin", LoginAsync),
                new Command(Section.SigningIn, "logout", string.Empty, "end the session and forget the login", LogoutAsync),
                new Command(Section.SigningIn, "whoami", string.Empty, "the server and who commands act as", WhoAmIAsync),
                new Command(Section.SigningIn, "version", string.Empty, "this CLI's version and, when signed in, the server's; fails when the server cannot be asked", VersionAsync),

                new Command(Section.Shelves, "shelves", string.Empty, "list the shelves you can reach", ListShelvesAsync),
                new Command(Section.Shelves, "shelf info", "<shelf>", "a shelf's usage and quota", ShelfInfoAsync),
                new Command(Section.Shelves, "shelf create", "<shelf> [--quota <bytes>]", "create a shelf", CreateShelfAsync),
                new Command(Section.Shelves, "shelf update", "<shelf> [--name <new-name>] [--quota <bytes> | --no-quota]", "rename a shelf or change its quota", UpdateShelfAsync),
                new Command(Section.Shelves, "shelf delete", "<shelf>", "delete an empty shelf, trash included", DeleteShelfAsync),

                new Command(Section.Files, "ls", "<shelf>[:<path>]", "what a directory holds", ListAsync),
                new Command(Section.Files, "stat", "<shelf>:<path>", "a file's record with what the server read from its contents (when and where it was taken, the camera, its length, a PDF's title and pages) and the fields plugins declare, or a directory's record", StatAsync),
                new Command(Section.Files, "tree", "<shelf>[:<path>] [--depth <n>] [--limit <n>] [--after <cursor>]", "everything under a directory, by path, at any depth or down to --depth levels", TreeAsync),
                new Command(Section.Files, "put", "<local-file>|<local-folder>|- <shelf>:<path> [--overwrite] [--type <content-type>] [--description <text>] [--encrypt] [--password-file <file>]", "store a file, - for stdin, or a whole folder; a path ending in / keeps the local name; encrypted with the folder's password under an encrypted folder, or with a new one given --encrypt", PutAsync),
                new Command(Section.Files, "get", "<shelf>:<path> [<local-file>|<local-folder>|-] [--overwrite] [--decrypt] [--password-file <file>]", "save a file, - for stdout, or a whole directory; an encrypted file is saved as its age bytes, named .age in a folder, unless --decrypt or --password-file decrypts it", GetAsync),
                new Command(Section.Files, "encrypt", "<shelf>:<path> [--password-file <file>]", "encrypt a file, or a folder and every file under it, with a password that never leaves this machine; the unencrypted contents are deleted at once, and a lost password cannot be recovered", EncryptAsync),
                new Command(Section.Files, "decrypt", "<shelf>:<path> [--password-file <file>]", "remove a file's or a folder's encryption", DecryptAsync),
                new Command(Section.Files, "describe", "<shelf>:<path> [[<shelf>:]<path>...] <text> | --clear", "set one description on files, which find matches too, or remove theirs with --clear", DescribeAsync),
                new Command(Section.Files, "react", "<shelf>:<path> [[<shelf>:]<path>...] <reaction>", $"give files a reaction as you, which find --reaction and --my-reaction find them by: {TextFormat.ReactionKinds}", (arguments, token) => ReactAsync(arguments, given: true, token)),
                new Command(Section.Files, "unreact", "<shelf>:<path> [[<shelf>:]<path>...] <reaction>", "take your reaction back from files", (arguments, token) => ReactAsync(arguments, given: false, token)),
                new Command(Section.Files, "share", "<shelf>:<path> [--opens <page|file>] [--expires <30m|12h|7d>]", string.Create(CultureInfo.InvariantCulture, $"a link to a file or folder that works without signing in; a file's opens as the file unless --opens page, a folder's as a page; {ShareLink.Lifetime.Default.TotalHours} hours by default, at most {ShareLink.Lifetime.Max.TotalDays} days, or until revoked"), ShareAsync),
                new Command(Section.Files, "link list", "<shelf>", "the shelf's share and upload links that have not run out: yours, or every one if you may write there", ListLinksAsync),
                new Command(Section.Files, "link revoke", "<shelf> <link-id>", "end a link, so nothing more is served through it: yours, or any if you may write there", RevokeLinkAsync),
                new Command(
                    Section.Files,
                    "find",
                    CriteriaUsage,
                    "files under a directory whose name, description, the title or camera its contents carry, or a field a plugin declares to be searched holds <text>, ignoring case, and that meet every option; --no-description finds the files left to describe; --reaction finds the files anyone gave a reaction, --my-reaction those you did; the --taken, --has-gps, duration and page options ask what the server read from the contents; --plugin-field, which may be given several times, asks about a field a plugin declares: 'plugin.field' has it, '!plugin.field' has not, 'plugin.field~text', 'plugin.field=1..5', 'plugin.field=2026-01-01..2026-02-01' in UTC, 'plugin.field=true'; other times are ISO 8601, local without an offset",
                    FindAsync),
                new Command(
                    Section.Files,
                    "find-duplicates",
                    CriteriaUsage,
                    "files with exactly the same contents, in groups, most repeated bytes first, among the files find would find; encrypted and empty files are left out",
                    FindDuplicatesAsync),
                new Command(Section.Files, "mkdir", "<shelf>:<path>", "create a directory with any missing parents", MakeDirectoryAsync),
                new Command(Section.Files, "mv", "<shelf>:<path> [[<shelf>:]<path>...] [<shelf>:]<new-path>", "move or rename a file or a directory within its shelf, or several into the directory last named; a new path ending in / is a directory to move into", MoveAsync),
                new Command(Section.Files, "rm", "<shelf>:<path>", "move a file, or a directory with everything in it, to the trash", RemoveAsync),

                new Command(Section.Trash, "trash", "<shelf>", "what can be restored, with each deletion's id", TrashAsync),
                new Command(Section.Trash, "restore", "<shelf> <deletion-id>", "put back what a deletion took", RestoreAsync),
                new Command(Section.Trash, "get-deleted", "<shelf> <deletion-id> [<local-file>|<local-folder>|-] [--path <path>] [--overwrite] [--decrypt] [--password-file <file>]", "save what a deletion took without restoring it, as get saves, a directory with the paths it had (--path: only the file or directory it took there); works on a replica, for a file purged on its primary", GetDeletedAsync),
                new Command(Section.Trash, "empty-trash", "<shelf>", "delete a shelf's trash for good", EmptyTrashAsync),

                new Command(Section.Users, "passwd", string.Empty, "change your password; both are read from the terminal or stdin", ChangePasswordAsync),
                new Command(Section.Users, "users", string.Empty, "every user", ListUsersAsync),
                new Command(Section.Users, "user create", "<email> --name <display-name> [--admin]", "create a user; the password is read from the terminal or stdin", CreateUserAsync),
                new Command(Section.Users, "user admin", "<user>", "make a user an admin; <user> is an email or an id", (arguments, token) => SetAdminAsync(arguments, admin: true, token)),
                new Command(Section.Users, "user no-admin", "<user>", "make an admin a user again", (arguments, token) => SetAdminAsync(arguments, admin: false, token)),
                new Command(Section.Users, "user delete", "<user>", "delete a user", DeleteUserAsync),
                new Command(Section.Users, "grants", "<shelf>", "who has been given access to a shelf", ListGrantsAsync),
                new Command(Section.Users, "grant", $"<shelf> <user> {PermissionNames.AccessWords}", "give a user access to a shelf", GrantAsync),
                new Command(Section.Users, "revoke", "<shelf> <user>", "take a user's access to a shelf away", RevokeAsync),
                new Command(Section.Users, "keys", "<shelf>", "the keys working on a shelf, each with all its shelves", ListKeysAsync),
                new Command(Section.Users, "key create", $"<shelf> <name> {PermissionNames.KeyWords}", "create a key on a shelf; its secret is shown once", CreateKeyAsync),
                new Command(Section.Users, "key grant", $"<key-id> <shelf> {PermissionNames.KeyWords}", "give a key another shelf, or change its access there", GrantKeyAsync),
                new Command(Section.Users, "key ungrant", "<key-id> <shelf>", "take a shelf from a key; a key goes with its last shelf", UngrantKeyAsync),
                new Command(Section.Users, "key delete", "<key-id>", "delete a key from every shelf", DeleteKeyAsync),

                new Command(Section.Replication, "replication", string.Empty, "this server's replicas and how many changes each is behind, or the primary it follows", ReplicationStatusAsync),
                new Command(Section.Replication, "replication code", string.Empty, string.Create(CultureInfo.InvariantCulture, $"a pairing code for one new replica, usable once within {PairingCodeResponse.Lifetime.TotalMinutes} minutes"), PairingCodeAsync),
                new Command(Section.Replication, "replication follow", "<code> --name <replica-name>", "make this server a replica of the one that made the code, named so there; only a server without shelves can, and it takes the primary's shelves and users, its own users replaced", FollowAsync),
                new Command(Section.Replication, "replication forget", "<replica>", "unpair a replica, named by id or name; it can no longer read this server's changes", ForgetReplicaAsync),
                new Command(Section.Replication, "replication promote", string.Empty, "stop following the primary, so this server takes writes", PromoteAsync),
            };
        }

        private enum Section
        {
            SigningIn,
            Shelves,
            Files,
            Trash,
            Users,
            Replication,
        }

        /// <summary>Every command, by section, with the options every command takes.</summary>
        public string Help
        {
            get
            {
                StringBuilder help = new StringBuilder("byteshelf: a ByteShelf server from the terminal. Places on a shelf are written shelf:/path.");
                foreach (IGrouping<Section, Command> section in _commands.GroupBy(command => command.Section))
                {
                    help.AppendLine().AppendLine().Append(SectionTitle(section.Key));
                    foreach (Command command in section)
                    {
                        string usage = $"  {command.Name} {command.Arguments}".TrimEnd();
                        help.AppendLine().Append(usage.PadRight(UsageColumn));
                        help.Append(usage.Length < UsageColumn ? " " : Environment.NewLine + new string(' ', UsageColumn + 1));
                        help.Append(command.Summary);
                    }
                }

                return help.AppendLine().AppendLine()
                    .AppendLine("Options: --json prints results as JSON, and nothing for a command without one. -- ends the options, for a path starting with --.")
                    .Append("byteshelf --mcp runs an MCP server on stdin and stdout.")
                    .ToString();
            }
        }

        public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            try
            {
                List<string> words = args.Where(word => word != "--json").ToList();
                _json = words.Count != args.Count;
                if (words.Count == 0 || words[0] is "help" or "--help" or "-h")
                {
                    _terminal.Output.WriteLine(Help);
                    return Succeeded;
                }

                (Command command, int nameWords) = Find(words);
                await command.RunAsync(ArgumentList.Parse(words.Skip(nameWords).ToList()), cancellationToken);
                return Succeeded;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Interrupted;
            }
            catch (Exception exception) when (Failure.From(exception) is Failure failure)
            {
                _terminal.Error.WriteLine(failure.Message);
                return failure.IsMisuse ? Misused : Failed;
            }
        }

        private static string SectionTitle(Section section)
        {
            return section switch
            {
                Section.SigningIn => "Signing in (kept in the config file; BYTESHELF_URL and BYTESHELF_KEY override it):",
                Section.Shelves => "Shelves:",
                Section.Files => "Files and directories:",
                Section.Trash => "Trash:",
                Section.Users => "Users, access and keys (admins, except passwd):",
                Section.Replication => "Replication (admins; the server's own --replication-status and the like need no login):",
                _ => throw new ArgumentOutOfRangeException(nameof(section), section, "A section without a title."),
            };
        }

        /// <summary>The command the first one or two words name, and how many words its name takes.</summary>
        /// <exception cref="UsageException">They name none.</exception>
        private (Command Command, int NameWords) Find(List<string> words)
        {
            Command? command = words.Count > 1 ? _commands.FirstOrDefault(candidate => candidate.Name == $"{words[0]} {words[1]}") : null;
            if (command != null)
            {
                return (command, 2);
            }

            command = _commands.FirstOrDefault(candidate => candidate.Name == words[0]);
            if (command != null)
            {
                return (command, 1);
            }

            string[] subcommands = _commands.Where(candidate => candidate.Name.StartsWith(words[0] + " ", StringComparison.Ordinal)).Select(candidate => candidate.Name).ToArray();
            throw new UsageException(subcommands.Length > 0
                ? $"'{words[0]}' needs a subcommand: {string.Join(", ", subcommands)}."
                : $"Unknown command '{words[0]}'. Run 'byteshelf help' for the commands.");
        }

        private async Task LoginAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string server = arguments.Required(0, "server-url");
            string? email = arguments.Value("--email");
            bool useKey = arguments.Flag("--key");
            arguments.EnsureAllUsed();
            if ((email == null) == !useKey)
            {
                throw new UsageException("Sign in with --email <email> or with --key, one of them.");
            }

            if (useKey)
            {
                await _clients.UseKeyAsync(server, _terminal.ReadSecret("Shelf key: ", Terminal.NotGiven("shelf key"), cancellationToken), cancellationToken);
            }
            else
            {
                await _clients.SignInAsync(server, email!, _terminal.ReadSecret("Password: ", Terminal.NotGiven("password"), cancellationToken), cancellationToken);
            }

            _terminal.Output.WriteLine($"Signed in to {_clients.Describe()}.");
        }

        private async Task LogoutAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            arguments.EnsureAllUsed();
            await _clients.SignOutAsync(cancellationToken);
            Done("Signed out.");
        }

        private async Task WhoAmIAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            arguments.EnsureAllUsed();
            string description = _clients.Describe() ?? throw new UsageException("Not signed in. Run 'byteshelf login'.");
            IByteShelfClient client = await _clients.OpenAsync(cancellationToken);
            try
            {
                Print(await client.GetCurrentUserAsync(cancellationToken), ByteShelfJsonContext.Default.UserInfo, user => $"{description}{Environment.NewLine}{TextFormat.User(user)}");
            }
            catch (ByteShelfException exception) when (exception.Code == ErrorCodes.Unauthenticated)
            {
                // A key is not a user, so the users endpoint refuses it; the shelves it reaches say
                // what it is. A session that has ended is refused here too, and throws on.
                Print(await client.GetShelvesAsync(cancellationToken), ByteShelfJsonContext.Default.IReadOnlyListShelfInfo, shelves => $"{description}{Environment.NewLine}{TextFormat.Shelves(shelves)}");
            }
        }

        private async Task VersionAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            arguments.EnsureAllUsed();
            VersionReport report = new VersionReport { Cli = ReleaseVersion.Of(typeof(CliApp).Assembly) };
            string? description = null;
            string Text(VersionReport printed) => printed.Server == null
                ? $"byteshelf {printed.Cli}"
                : $"byteshelf {printed.Cli}{Environment.NewLine}server {printed.Server.Version} at {description}";

            try
            {
                description = _clients.Describe();
                if (description != null)
                {
                    report = new VersionReport { Cli = report.Cli, Server = await (await _clients.OpenAsync(cancellationToken)).GetServerVersionAsync(cancellationToken) };
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && Failure.From(exception) != null)
            {
                // The CLI's own version is printed even when the server cannot be asked, or the login
                // cannot be read; the failure then fails the command, so a script can tell.
                Print(report, CliOutputJsonContext.Default.VersionReport, Text);
                if (exception is ByteShelfException { IsNotFound: true })
                {
                    // Servers before 2.3.0 have no release route, and answer 404 for it.
                    throw new IOException("The server is older than 2.3.0, the first to answer its version.", exception);
                }

                throw;
            }

            Print(report, CliOutputJsonContext.Default.VersionReport, Text);
        }

        private async Task ListShelvesAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            arguments.EnsureAllUsed();
            Print(await (await _clients.OpenAsync(cancellationToken)).GetShelvesAsync(cancellationToken), ByteShelfJsonContext.Default.IReadOnlyListShelfInfo, TextFormat.Shelves);
        }

        private async Task ShelfInfoAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            arguments.EnsureAllUsed();
            Print(await (await ShelfAsync(shelf, cancellationToken)).GetInfoAsync(cancellationToken), ByteShelfJsonContext.Default.ShelfInfo, TextFormat.Shelf);
        }

        private async Task CreateShelfAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string name = arguments.Required(0, "shelf");
            long? quota = arguments.Bytes("--quota");
            arguments.EnsureAllUsed();
            Print(await (await _clients.OpenAsync(cancellationToken)).CreateShelfAsync(name, quota, cancellationToken), ByteShelfJsonContext.Default.ShelfInfo, TextFormat.Shelf);
        }

        private async Task UpdateShelfAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelfName = arguments.Required(0, "shelf");
            string? name = arguments.Value("--name");
            long? quota = arguments.Bytes("--quota");
            bool noQuota = arguments.Flag("--no-quota");
            arguments.EnsureAllUsed();
            if (noQuota && quota != null)
            {
                throw new UsageException("Give --quota or --no-quota, not both.");
            }

            // The update replaces both settings, so whatever is not given keeps its current value.
            IShelfClient shelf = await ShelfAsync(shelfName, cancellationToken);
            ShelfInfo current = await shelf.GetInfoAsync(cancellationToken);
            ShelfInfo updated = await shelf.UpdateAsync(name ?? current.Name, noQuota ? null : quota ?? current.QuotaBytes, cancellationToken);
            Print(updated, ByteShelfJsonContext.Default.ShelfInfo, TextFormat.Shelf);
        }

        private async Task DeleteShelfAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            arguments.EnsureAllUsed();
            await (await ShelfAsync(shelf, cancellationToken)).DeleteAsync(cancellationToken);
            Done("Deleted the shelf.");
        }

        private async Task ListAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            arguments.EnsureAllUsed();
            DirectoryListing listing = await (await ShelfAsync(location.Shelf, cancellationToken)).ListAsync(location.Path, cancellationToken);
            Print(listing, ByteShelfJsonContext.Default.DirectoryListing, TextFormat.Listing);
        }

        private async Task StatAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            arguments.EnsureAllUsed();
            IShelfClient shelf = await ShelfAsync(location.Shelf, cancellationToken);
            if (_json)
            {
                // The record as the server answers it; what the contents say is another answer.
                PrintEntry(await Entries.GetAsync(shelf, location.Path, cancellationToken), TextFormat.Entry);
                return;
            }

            (Entry entry, FileMetadata? metadata, IReadOnlyList<GivenReaction>? reactions) = await Entries.GetInfoAsync(shelf, location.Path, cancellationToken);
            PrintEntry(entry, described => TextFormat.Info(described, metadata, reactions));
        }

        private async Task PutAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string source = arguments.Required(0, "local-file");
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(1, "shelf:path"));
            UploadOptions options = new UploadOptions
            {
                Overwrite = arguments.Flag("--overwrite"),
                ContentType = arguments.Value("--type"),
                Description = arguments.Value("--description"),
            };
            bool encrypt = arguments.Flag("--encrypt");
            Func<PasswordUse, string> password = PasswordFrom(arguments, source == "-", cancellationToken);
            arguments.EnsureAllUsed();
            IShelfClient shelf = await ShelfAsync(location.Shelf, cancellationToken);
            bool isFolder = source != "-" && Directory.Exists(source);
            string target = source == "-" ? location.Path : location.FilePathFor(Path.GetFileName(Path.TrimEndingDirectorySeparator(source)));

            // Under an encrypted folder the files must be encrypted with its password; elsewhere only when asked.
            EncryptedFolder? folder = (await shelf.GetEncryptionAsync(target, cancellationToken)).EncryptedBy;
            Encryptor? encryptWith = folder != null || encrypt
                ? new Encryptor(await Encrypting.PasswordForAsync(folder, PasswordUse.New, password, cancellationToken), _encryptionWorkFactor)
                : null;

            if (isFolder)
            {
                if (options.ContentType != null || options.Description != null)
                {
                    throw new UsageException("--type and --description are for one file, not a folder.");
                }

                FolderDone(await FolderTransfers.UploadAsync(shelf, source, location, options.Overwrite, cancellationToken, encryptWith), "Uploaded");
                return;
            }

            ShelfFile stored;
            if (source == "-")
            {
                await using Stream input = _terminal.OpenInput();
                stored = await Transfers.UploadStreamAsync(shelf, location, input, "Standard input", options, cancellationToken, encryptWith);
            }
            else
            {
                stored = await Transfers.UploadFileAsync(shelf, source, location, options, cancellationToken, encryptWith);
            }

            Print(stored, ByteShelfJsonContext.Default.ShelfFile, TextFormat.Stored);
        }

        private async Task GetAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            string? target = arguments.Optional(1);
            bool overwrite = arguments.Flag("--overwrite");
            // A password file alone asks to decrypt too.
            bool decryptAsked = arguments.Flag("--decrypt");
            bool passwordFileGiven = arguments.Value("--password-file") != null;
            Func<PasswordUse, string> password = PasswordFrom(arguments, readsInput: false, cancellationToken);
            arguments.EnsureAllUsed();
            bool decrypt = decryptAsked || passwordFileGiven;
            IShelfClient shelf = await ShelfAsync(location.Shelf, cancellationToken);

            Entry? entry = location.Path == ShelfPath.Root ? null : await Entries.GetAsync(shelf, location.Path, cancellationToken);
            if (entry?.File is not ShelfFile file)
            {
                if (target == "-")
                {
                    throw new UsageException($"'{location}' is a directory; save it to a local folder, not to stdout.");
                }

                EncryptedFiles encrypted = decrypt
                    ? EncryptedFiles.DecryptedWith(await Encrypting.ExistingPasswordAsync(shelf, location.Path, password, cancellationToken))
                    : EncryptedFiles.SavedAsTheyAre;
                FolderDone(await FolderTransfers.DownloadAsync(shelf, location, target, overwrite, encrypted, cancellationToken), "Saved");
                return;
            }

            // An encrypted file is saved as the age file it is stored as, unless asked to decrypt it. Under an
            // encrypted folder the password asked for is the folder's, named and checked as for the folder.
            EncryptedFiles fileEncrypted = file.Encrypted && decrypt
                ? EncryptedFiles.DecryptedWith(await Encrypting.ExistingPasswordAsync(shelf, file.Path, password, cancellationToken))
                : EncryptedFiles.SavedAsTheyAre;
            await SaveFileAsync(FileSource.Live(shelf), file, target, overwrite, fileEncrypted, cancellationToken);
        }

        /// <summary>
        /// Saves what a deletion removed without restoring it, as <c>get</c> saves: the file deleted, or
        /// the directory with everything under it, keeping the paths it had.
        /// </summary>
        private async Task GetDeletedAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelfName = arguments.Required(0, "shelf");
            Guid deletionId = Id(arguments.Required(1, "deletion-id"), $"a deletion id; 'byteshelf trash {shelfName}' lists them");
            string? target = arguments.Optional(2);
            string? path = arguments.Value("--path");
            bool overwrite = arguments.Flag("--overwrite");
            bool decrypt = arguments.Flag("--decrypt") | arguments.Value("--password-file") != null;
            Func<PasswordUse, string> password = PasswordFrom(arguments, readsInput: false, cancellationToken);
            arguments.EnsureAllUsed();
            IShelfClient shelf = await ShelfAsync(shelfName, cancellationToken);

            DeletedEntry deleted = await Entries.GetDeletedAsync(shelf, deletionId, path, cancellationToken);

            // Checked against the folder the files were stored in, as get checks one, which may have been
            // deleted or moved since; outside one, a wrong password is told by each file it does not open.
            async Task<EncryptedFiles> DecryptedAsync() => EncryptedFiles.DecryptedWith(
                await Encrypting.PasswordForAsync(deleted.EncryptedBy, PasswordUse.Existing, password, cancellationToken));

            if (deleted.Entry.File is ShelfFile file)
            {
                EncryptedFiles fileEncrypted = file.Encrypted && decrypt ? await DecryptedAsync() : EncryptedFiles.SavedAsTheyAre;
                await SaveFileAsync(FileSource.Deleted(shelf, deletionId), file, target, overwrite, fileEncrypted, cancellationToken);
                return;
            }

            if (target == "-")
            {
                throw new UsageException($"'{deleted.Entry.Path}' was a directory; save it to a local folder, not to stdout.");
            }

            // As get does, --decrypt on a directory asks for a password even when nothing under it is
            // encrypted: it was asked for, and the two commands answer alike.
            EncryptedFiles encrypted = decrypt ? await DecryptedAsync() : EncryptedFiles.SavedAsTheyAre;
            FolderDone(await FolderTransfers.DownloadDeletionAsync(shelf, deletionId, deleted.Entry.Path, target, overwrite, encrypted, cancellationToken), "Saved");
        }

        /// <summary>Saves one file to <paramref name="target"/> (the working folder when null), or writes it to stdout for <c>-</c>.</summary>
        private async Task SaveFileAsync(FileSource source, ShelfFile file, string? target, bool overwrite, EncryptedFiles encrypted, CancellationToken cancellationToken)
        {
            if (target == "-")
            {
                await using Stream output = _terminal.OpenOutput();
                await Transfers.WriteAsync(source, file, output, encrypted, cancellationToken);
                return;
            }

            string saved = await Transfers.DownloadToFileAsync(source, file, target ?? ".", overwrite, encrypted, cancellationToken);
            Done(encrypted.KeepsEncrypted(file) ? TextFormat.SavedEncrypted(saved) : TextFormat.Saved(saved));
        }

        private async Task EncryptAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            Func<PasswordUse, string> password = PasswordFrom(arguments, readsInput: false, cancellationToken);
            arguments.EnsureAllUsed();

            FolderDone(await Encrypting.EncryptAsync(await ShelfAsync(location.Shelf, cancellationToken), location, password, _encryptionWorkFactor, cancellationToken), "Encrypted", "under");
        }

        private async Task DecryptAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            Func<PasswordUse, string> password = PasswordFrom(arguments, readsInput: false, cancellationToken);
            arguments.EnsureAllUsed();

            FolderDone(await Encrypting.DecryptAsync(await ShelfAsync(location.Shelf, cancellationToken), location, password, cancellationToken), "Decrypted", "under");
        }

        /// <summary>
        /// Where a command's password comes from, asked only once it is needed: the first line of
        /// <c>--password-file</c>, or the terminal without echo (or the next line of piped input), a new
        /// one typed twice. Never an argument, which would land in the shell's history.
        /// </summary>
        /// <param name="readsInput">Whether the command's standard input is its contents, which leaves the file the only way.</param>
        private Func<PasswordUse, string> PasswordFrom(ArgumentList arguments, bool readsInput, CancellationToken cancellationToken)
        {
            string? file = arguments.Value("--password-file");
            return use =>
            {
                if (file != null)
                {
                    string? line = File.Exists(file) ? File.ReadLines(file).FirstOrDefault() : throw new UsageException($"There is no password file {Path.GetFullPath(file)}.");
                    return string.IsNullOrEmpty(line) ? throw new UsageException($"The password file {Path.GetFullPath(file)} is empty.") : line;
                }

                string? folder = use.FolderPath;
                string needed = folder != null ? $"'{folder}' is an encrypted folder, so its password is needed" : "A password is needed";
                if (readsInput)
                {
                    throw new UsageException($"{needed}, and standard input carries the contents: give it in a file with --password-file.");
                }

                // Without a terminal, standard input carries it; one asked for twice comes on two lines.
                string password = folder != null
                    ? _terminal.ReadSecret($"Password of the encrypted folder '{folder}': ", $"{needed}: {Terminal.HowToGive}{OrPasswordFile}.", cancellationToken)
                    : _terminal.ReadSecret("Password: ", Terminal.NotGiven("password", OrPasswordFile), cancellationToken);
                if (use.IsNew && _terminal.ReadSecret("Password again: ", $"The password was given only once: give it again on the next line of standard input,{OrPasswordFile}.", cancellationToken) != password)
                {
                    throw new UsageException("The two passwords differ.");
                }

                return password;
            };
        }

        private async Task DescribeAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            bool clear = arguments.Flag("--clear");
            IReadOnlyList<string> words = arguments.From(0);
            arguments.EnsureAllUsed();

            // With --clear every word is a file; without it the last is the text. Text given with --clear
            // is read as one more file, which is refused as not found and fails the command: refusing
            // words that look unlike a path would be a path rule no other command has, as every command
            // takes a path without its leading /.
            int files = clear ? words.Count : words.Count - 1;
            if (files < 1)
            {
                throw new UsageException("Give the files' <shelf>:<path> and the description's <text>, or --clear to remove theirs.");
            }

            (string shelf, IReadOnlyList<string> paths) = ShelfLocation.ParseAll(words.Take(files).ToList());
            SetDescriptionsRequest request = new SetDescriptionsRequest { Paths = paths, Description = clear ? null : words[^1] };

            IReadOnlyList<DescriptionResult> results = await (await ShelfAsync(shelf, cancellationToken)).SetDescriptionsAsync(request, cancellationToken);
            PrintBatch(results, ByteShelfJsonContext.Default.IReadOnlyListDescriptionResult, TextFormat.Descriptions);
        }

        private async Task ReactAsync(ArgumentList arguments, bool given, CancellationToken cancellationToken)
        {
            IReadOnlyList<string> words = arguments.From(0);
            arguments.EnsureAllUsed();
            if (words.Count < 2)
            {
                throw new UsageException($"Give the files' <shelf>:<path> and the reaction, one of {TextFormat.ReactionKinds}.");
            }

            FileReaction reaction = ReactionNames.Parse(words[^1]);
            (string shelf, IReadOnlyList<string> paths) = ShelfLocation.ParseAll(words.Take(words.Count - 1).ToList());

            IReadOnlyList<ReactionResult> results = await (await ShelfAsync(shelf, cancellationToken)).SetReactionsAsync(SetReactionsRequest.ForPaths(paths, reaction, given), cancellationToken);
            PrintBatch(results, ByteShelfJsonContext.Default.IReadOnlyListReactionResult, reacted => TextFormat.Reactions(reacted, reaction, given));
        }

        private async Task ShareAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            ShareOpens? opens = LinkOpens.Parse(arguments.Value("--opens"));
            TimeSpan? lifetime = LinkLifetimes.ForShare(arguments.Value("--expires"));
            arguments.EnsureAllUsed();

            ShareLink link = await (await ShelfAsync(location.Shelf, cancellationToken)).CreateShareLinkAsync(location.Path, opens, lifetime, cancellationToken);
            Print(link, ByteShelfJsonContext.Default.ShareLink, TextFormat.Link);
        }

        private async Task ListLinksAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            arguments.EnsureAllUsed();
            Print(await (await ShelfAsync(shelf, cancellationToken)).GetLinksAsync(cancellationToken), ByteShelfJsonContext.Default.IReadOnlyListShelfLink, TextFormat.Links);
        }

        private async Task RevokeLinkAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            Guid linkId = Id(arguments.Required(1, "link-id"), $"a link id; 'byteshelf link list {shelf}' lists them");
            arguments.EnsureAllUsed();
            await (await ShelfAsync(shelf, cancellationToken)).RevokeLinkAsync(linkId, cancellationToken);
            Done(TextFormat.Revoked);
        }

        private async Task FindAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            FileSearch search = new FileSearch(Criteria(location, arguments))
            {
                Limit = arguments.Count("--limit"),
                After = arguments.Value("--after"),
            };
            arguments.EnsureAllUsed();

            FileSearchResults found = await (await ShelfAsync(location.Shelf, cancellationToken)).SearchAsync(search, cancellationToken);
            Print(found, ByteShelfJsonContext.Default.FileSearchResults, results => TextFormat.SearchResults(results, MoreAfter));
        }

        private async Task FindDuplicatesAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            string? after = arguments.Value("--after");
            DuplicateSearch search = new DuplicateSearch(Criteria(location, arguments))
            {
                Limit = arguments.Count("--limit"),
                After = after == null ? null : DuplicateCursor.Parse(after),
            };
            arguments.EnsureAllUsed();

            DuplicateSearchResults found = await (await ShelfAsync(location.Shelf, cancellationToken)).FindDuplicatesAsync(search, cancellationToken);
            Print(found, ByteShelfJsonContext.Default.DuplicateSearchResults, results => TextFormat.Duplicates(results, MoreAfter));
        }

        /// <summary>The criteria find and find-duplicates read, as <see cref="CriteriaUsage"/> lists them: under <paramref name="location"/>.</summary>
        private static FileCriteria Criteria(ShelfLocation location, ArgumentList arguments)
        {
            return new FileCriteria
            {
                Under = location.Path,
                Text = arguments.Optional(1),
                ContentType = arguments.Value("--type"),
                MinSizeBytes = arguments.Bytes("--min-size"),
                MaxSizeBytes = arguments.Bytes("--max-size"),
                CreatedFrom = arguments.Time("--created-from"),
                CreatedBefore = arguments.Time("--created-before"),
                UpdatedFrom = arguments.Time("--updated-from"),
                UpdatedBefore = arguments.Time("--updated-before"),
                Sha256 = arguments.Value("--sha256"),
                HasDescription = HasDescription(arguments),
                TakenFrom = arguments.Time("--taken-from"),
                TakenBefore = arguments.Time("--taken-before"),
                HasGps = arguments.Flag("--has-gps"),
                MinDurationSeconds = arguments.Seconds("--min-duration"),
                MaxDurationSeconds = arguments.Seconds("--max-duration"),
                MinPageCount = arguments.Count("--min-pages"),
                MaxPageCount = arguments.Count("--max-pages"),
                PluginFields = arguments.Values("--plugin-field").Select(PluginFieldFilter.Parse).ToList(),
                Reaction = arguments.Value("--reaction") is string reaction ? ReactionNames.Parse(reaction) : null,
                MyReaction = arguments.Value("--my-reaction") is string myReaction ? ReactionNames.Parse(myReaction) : null,
            };
        }

        /// <summary>Whether a file must have a description: true for --has-description, false for --no-description, null for neither.</summary>
        /// <exception cref="UsageException">Both are given.</exception>
        private static bool? HasDescription(ArgumentList arguments)
        {
            bool has = arguments.Flag("--has-description");
            bool none = arguments.Flag("--no-description");
            if (has && none)
            {
                throw new UsageException("--has-description and --no-description cannot both be given.");
            }

            if (has)
            {
                return true;
            }

            if (none)
            {
                return false;
            }

            return null;
        }

        private async Task TreeAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            TreeQuery query = new TreeQuery
            {
                Under = location.Path,
                Depth = arguments.Count("--depth"),
                Limit = arguments.Count("--limit"),
                After = arguments.Value("--after"),
            };
            arguments.EnsureAllUsed();

            DirectoryTree tree = await (await ShelfAsync(location.Shelf, cancellationToken)).ListTreeAsync(query, cancellationToken);
            Print(tree, ByteShelfJsonContext.Default.DirectoryTree, page => TextFormat.Tree(page, MoreAfter));
        }

        /// <summary>How to ask for the page after <paramref name="cursor"/>, quoted for a POSIX shell.</summary>
        private static string MoreAfter(string cursor)
        {
            return $"More: add --after '{cursor.Replace("'", "'\\''", StringComparison.Ordinal)}'";
        }

        /// <summary>Prints what a folder transfer did; one that did not reach everything fails, so a script sees it.</summary>
        /// <exception cref="IOException">Something was left out, or the transfer stopped early.</exception>
        private void FolderDone(FolderTransferResult result, string verb, string where = "to")
        {
            Done(TextFormat.FolderTransfer(result, verb, where));
            if (!result.IsComplete)
            {
                throw new IOException(TextFormat.FolderTransferFailure(result));
            }
        }

        private async Task MakeDirectoryAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            arguments.EnsureAllUsed();
            ShelfDirectory created = await (await ShelfAsync(location.Shelf, cancellationToken)).CreateDirectoryAsync(location.Path, cancellationToken);
            Print(created, ByteShelfJsonContext.Default.ShelfDirectory, TextFormat.Directory);
        }

        private async Task MoveAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            IReadOnlyList<string> words = arguments.From(0);
            arguments.EnsureAllUsed();
            if (words.Count < 2)
            {
                throw new UsageException(words.Count == 0 ? "Missing <shelf:path>." : "Missing <new-path>.");
            }

            (string shelf, IReadOnlyList<string> paths) = ShelfLocation.ParseAll(words.SkipLast(1).ToList());
            ShelfLocation destination = ShelfLocation.On(shelf, words[^1]);

            // Into a directory, each keeping its name, for several or for a destination written ending
            // in /, as put keeps a file's name there; else one move to the new path.
            MoveEntriesRequest request = paths.Count > 1 || destination.NamesADirectory
                ? new MoveEntriesRequest { Paths = paths, IntoDirectory = destination.Path }
                : new MoveEntriesRequest { Moves = new[] { new EntryMove { Path = paths[0], ToPath = destination.Path } } };

            IReadOnlyList<EntryMoveResult> results = await (await ShelfAsync(shelf, cancellationToken)).MoveAsync(request, cancellationToken);
            PrintBatch(results, ByteShelfJsonContext.Default.IReadOnlyListEntryMoveResult, TextFormat.Moves);
        }

        private async Task RemoveAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            ShelfLocation location = ShelfLocation.Parse(arguments.Required(0, "shelf:path"));
            arguments.EnsureAllUsed();
            TrashEntry deleted = await Entries.DeleteAsync(await ShelfAsync(location.Shelf, cancellationToken), location.Path, cancellationToken);
            Print(deleted, ByteShelfJsonContext.Default.TrashEntry, TextFormat.Trashed);
        }

        private async Task TrashAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            arguments.EnsureAllUsed();
            Print(await (await ShelfAsync(shelf, cancellationToken)).GetTrashAsync(cancellationToken), ByteShelfJsonContext.Default.IReadOnlyListTrashEntry, TextFormat.Trash);
        }

        private async Task RestoreAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            Guid deletionId = Id(arguments.Required(1, "deletion-id"), $"a deletion id; 'byteshelf trash {shelf}' lists them");
            arguments.EnsureAllUsed();
            await (await ShelfAsync(shelf, cancellationToken)).RestoreAsync(deletionId, cancellationToken);
            Done(TextFormat.Restored);
        }

        private async Task EmptyTrashAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            arguments.EnsureAllUsed();
            await (await ShelfAsync(shelf, cancellationToken)).EmptyTrashAsync(cancellationToken);
            Done(TextFormat.EmptiedTrash);
        }

        private async Task ChangePasswordAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            arguments.EnsureAllUsed();
            IByteShelfClient client = await _clients.OpenAsync(cancellationToken);
            string current = _terminal.ReadSecret("Current password: ", Terminal.NotGiven("current password"), cancellationToken);
            string replacement = _terminal.ReadSecret("New password: ", Terminal.NotGiven("new password", ", after the current one"), cancellationToken);
            await client.ChangePasswordAsync(current, replacement, cancellationToken);
            Done("Changed your password.");
        }

        private async Task ListUsersAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            arguments.EnsureAllUsed();
            Print(await (await _clients.OpenAsync(cancellationToken)).GetUsersAsync(cancellationToken), ByteShelfJsonContext.Default.IReadOnlyListUserInfo, TextFormat.Users);
        }

        private async Task CreateUserAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string email = arguments.Required(0, "email");
            string displayName = arguments.Value("--name") ?? throw new UsageException("Give the user's --name.");
            bool admin = arguments.Flag("--admin");
            arguments.EnsureAllUsed();
            IByteShelfClient client = await _clients.OpenAsync(cancellationToken);
            CreateUserRequest request = new CreateUserRequest
            {
                Email = email,
                DisplayName = displayName,
                Password = _terminal.ReadSecret($"Password for {email}: ", Terminal.NotGiven($"password for {email}"), cancellationToken),
                Roles = admin ? new[] { UserRoles.Admin } : Array.Empty<string>(),
            };

            Print(await client.CreateUserAsync(request, cancellationToken), ByteShelfJsonContext.Default.UserInfo, TextFormat.User);
        }

        private async Task SetAdminAsync(ArgumentList arguments, bool admin, CancellationToken cancellationToken)
        {
            string user = arguments.Required(0, "user");
            arguments.EnsureAllUsed();
            IByteShelfClient client = await _clients.OpenAsync(cancellationToken);
            UserInfo found = await FindUserAsync(client, user, cancellationToken);
            IReadOnlyList<string> roles = admin
                ? found.Roles.Append(UserRoles.Admin).ToList()
                : found.Roles.Where(role => role != UserRoles.Admin).ToList();
            await client.SetUserRolesAsync(found.Id, roles, cancellationToken);
            Done(admin ? $"{found.Email} is an admin." : $"{found.Email} is no longer an admin.");
        }

        private async Task DeleteUserAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string user = arguments.Required(0, "user");
            arguments.EnsureAllUsed();
            IByteShelfClient client = await _clients.OpenAsync(cancellationToken);
            UserInfo found = await FindUserAsync(client, user, cancellationToken);
            await client.DeleteUserAsync(found.Id, cancellationToken);
            Done($"Deleted {found.Email}.");
        }

        private async Task ListGrantsAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            arguments.EnsureAllUsed();
            Print(await (await ShelfAsync(shelf, cancellationToken)).GetGrantsAsync(cancellationToken), ByteShelfJsonContext.Default.IReadOnlyListShelfAccessGrant, TextFormat.Grants);
        }

        private async Task GrantAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            string user = arguments.Required(1, "user");
            ShelfAccessPermission permission = PermissionNames.ParseAccess(arguments.Required(2, "access"));
            arguments.EnsureAllUsed();
            UserInfo found = await FindUserAsync(await _clients.OpenAsync(cancellationToken), user, cancellationToken);
            ShelfAccessGrant granted = await (await ShelfAsync(shelf, cancellationToken)).SetGrantAsync(found.Id, permission, cancellationToken);
            Print(granted, ByteShelfJsonContext.Default.ShelfAccessGrant, TextFormat.Grant);
        }

        private async Task RevokeAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            string user = arguments.Required(1, "user");
            arguments.EnsureAllUsed();
            UserInfo found = await FindUserAsync(await _clients.OpenAsync(cancellationToken), user, cancellationToken);
            await (await ShelfAsync(shelf, cancellationToken)).RemoveGrantAsync(found.Id, cancellationToken);
            Done($"{found.Email} no longer has access to {shelf}.");
        }

        private async Task ListKeysAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            arguments.EnsureAllUsed();
            Print(await (await ShelfAsync(shelf, cancellationToken)).GetKeysAsync(cancellationToken), ByteShelfJsonContext.Default.IReadOnlyListShelfKeyInfo, TextFormat.Keys);
        }

        private async Task CreateKeyAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string shelf = arguments.Required(0, "shelf");
            string name = arguments.Required(1, "name");
            ShelfPermission permission = PermissionNames.ParseKey(arguments.Required(2, "access"));
            arguments.EnsureAllUsed();
            Print(await (await ShelfAsync(shelf, cancellationToken)).CreateKeyAsync(name, permission, cancellationToken), ByteShelfJsonContext.Default.CreatedShelfKey, TextFormat.CreatedKey);
        }

        private async Task GrantKeyAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            Guid keyId = KeyId(arguments.Required(0, "key-id"));
            string shelf = arguments.Required(1, "shelf");
            ShelfPermission permission = PermissionNames.ParseKey(arguments.Required(2, "access"));
            arguments.EnsureAllUsed();
            ShelfKeyGrantInfo granted = await (await ShelfAsync(shelf, cancellationToken)).SetKeyGrantAsync(keyId, permission, cancellationToken);
            Print(granted, ByteShelfJsonContext.Default.ShelfKeyGrantInfo, TextFormat.KeyGrant);
        }

        private async Task UngrantKeyAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            Guid keyId = KeyId(arguments.Required(0, "key-id"));
            string shelf = arguments.Required(1, "shelf");
            arguments.EnsureAllUsed();
            await (await ShelfAsync(shelf, cancellationToken)).RemoveKeyGrantAsync(keyId, cancellationToken);
            Done($"The key no longer works on {shelf}; it was deleted if that was its last shelf.");
        }

        private async Task DeleteKeyAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            Guid keyId = KeyId(arguments.Required(0, "key-id"));
            arguments.EnsureAllUsed();
            await (await _clients.OpenAsync(cancellationToken)).DeleteKeyAsync(keyId, cancellationToken);
            Done("Deleted the key from every shelf.");
        }

        private static Guid KeyId(string text)
        {
            return Id(text, "a key id; 'byteshelf keys <shelf>' lists them");
        }

        private async Task ReplicationStatusAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            arguments.EnsureAllUsed();
            Print(await (await _clients.OpenAsync(cancellationToken)).GetReplicationAsync(cancellationToken), ByteShelfJsonContext.Default.ReplicationStatus, TextFormat.Replication);
        }

        private async Task PairingCodeAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            arguments.EnsureAllUsed();
            Print(await (await _clients.OpenAsync(cancellationToken)).CreatePairingCodeAsync(cancellationToken), ByteShelfJsonContext.Default.PairingCodeResponse, TextFormat.PairingCode);
        }

        private async Task FollowAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string code = arguments.Required(0, "code");
            string name = arguments.Value("--name") ?? throw new UsageException("Give this server's --name on the primary.");
            arguments.EnsureAllUsed();
            PairWithPrimaryRequest request = new PairWithPrimaryRequest { Code = code, Name = name };
            Print(await (await _clients.OpenAsync(cancellationToken)).FollowPrimaryAsync(request, cancellationToken), ByteShelfJsonContext.Default.ReplicationStatus, TextFormat.Followed);
        }

        private async Task ForgetReplicaAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            string replica = arguments.Required(0, "replica");
            arguments.EnsureAllUsed();
            IByteShelfClient client = await _clients.OpenAsync(cancellationToken);
            ReplicaLookup lookup = Replicas.Find((await client.GetReplicationAsync(cancellationToken)).Replicas, replica, "'byteshelf replication'");
            ReplicaInfo forgotten = lookup.Found
                ?? throw new ByteShelfException(lookup.Refusal!, lookup.Ambiguous ? ErrorCodes.Conflict : ErrorCodes.NotFound);

            await client.RemoveReplicaAsync(forgotten.Id, cancellationToken);
            Done(TextFormat.ReplicaRemoved(forgotten));
        }

        private async Task PromoteAsync(ArgumentList arguments, CancellationToken cancellationToken)
        {
            arguments.EnsureAllUsed();
            Print(await (await _clients.OpenAsync(cancellationToken)).PromoteAsync(cancellationToken), ByteShelfJsonContext.Default.PromoteResponse, TextFormat.Promoted);
        }

        /// <exception cref="UsageException"><paramref name="text"/> is not an id.</exception>
        private static Guid Id(string text, string what)
        {
            return Guid.TryParse(text, out Guid id) ? id : throw new UsageException($"'{text}' is not {what}.");
        }

        /// <summary>The user named by email or id.</summary>
        private static async Task<UserInfo> FindUserAsync(IByteShelfClient client, string user, CancellationToken cancellationToken)
        {
            IReadOnlyList<UserInfo> users = await client.GetUsersAsync(cancellationToken);
            UserInfo? found = Guid.TryParse(user, out Guid id)
                ? users.FirstOrDefault(candidate => candidate.Id == id)
                : users.FirstOrDefault(candidate => string.Equals(candidate.Email, user, StringComparison.OrdinalIgnoreCase));
            return found ?? throw new ByteShelfException($"There is no user '{user}'.", ErrorCodes.NotFound);
        }

        private async Task<IShelfClient> ShelfAsync(string name, CancellationToken cancellationToken)
        {
            return (await _clients.OpenAsync(cancellationToken)).Shelf(name);
        }

        private void Print<T>(T value, JsonTypeInfo<T> type, Func<T, string> text)
        {
            _terminal.Output.WriteLine(_json ? JsonSerializer.Serialize(value, type) : text(value));
        }

        /// <summary>Prints a batch's results; one with a refused item fails after, so a script sees it.</summary>
        /// <exception cref="IOException">An item was refused.</exception>
        private void PrintBatch<T>(IReadOnlyList<T> results, JsonTypeInfo<IReadOnlyList<T>> type, Func<IReadOnlyList<T>, string> text)
            where T : IEntryBatchResult
        {
            Print(results, type, text);
            int refused = results.Count(result => result.Error != null);
            if (refused > 0)
            {
                throw new IOException(TextFormat.Refused(refused, results.Count));
            }
        }

        private void PrintEntry(Entry entry, Func<Entry, string> text)
        {
            if (_json)
            {
                _terminal.Output.WriteLine(entry.File != null
                    ? JsonSerializer.Serialize(entry.File, ByteShelfJsonContext.Default.ShelfFile)
                    : JsonSerializer.Serialize(entry.Directory!, ByteShelfJsonContext.Default.ShelfDirectory));
            }
            else
            {
                _terminal.Output.WriteLine(text(entry));
            }
        }

        /// <summary>Reports an action without a result to print; with --json, prints nothing.</summary>
        private void Done(string message)
        {
            if (!_json)
            {
                _terminal.Output.WriteLine(message);
            }
        }

        private sealed record Command(Section Section, string Name, string Arguments, string Summary, Func<ArgumentList, CancellationToken, Task> RunAsync);
    }
}
