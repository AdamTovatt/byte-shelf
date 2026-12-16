using ByteShelf.Tools;
using ByteShelf.Tools.Mcp;
using ByteShelf.Server.Access.Auth;
using ByteShelf.Server.Access.Controllers;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Services;
using ByteShelf.Server.Replication.Services;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Shared.Errors;
using ByteShelf.Server.Version.Services;
using ByteShelfCommon;
using ModelContextProtocol.Server;

namespace ByteShelf.Server.Mcp
{
    /// <summary>
    /// What <c>/mcp</c> offers one call, made afresh for every request (it serves statelessly): the
    /// tools the program's access on any of its shelves allows (a key's grants, or a connection's shelves
    /// held to its user's access), only the reading ones on a replica, never the admin ones or the ones
    /// that work on the agent's own files; and instructions naming the server's release and each of its
    /// shelves with its access. A tool not marked with <see cref="ToolNeedsAttribute"/>
    /// is offered to no one. The API the tools call checks every call again, per shelf; the offer only
    /// keeps an agent from seeing tools that could only fail.
    /// </summary>
    internal static class McpCallerSetup
    {
        public static async Task ConfigureAsync(HttpContext httpContext, McpServerOptions options, CancellationToken cancellationToken)
        {
            IServiceProvider services = httpContext.RequestServices;
            ShelfCaller caller = ProgramCallerAuthenticationHandler.GetCaller(httpContext)
                ?? throw new InvalidOperationException("/mcp ran without the program its policy requires.");
            bool isReplica = await services.GetRequiredService<ReplicationState>().IsReplicaAsync();
            IReadOnlyList<ShelfAccess> shelves = await services.GetRequiredService<IShelfAccessResolver>().GetAccessesAsync(caller);
            if (shelves.Count == 0)
            {
                // A key works somewhere, but not at every moment: it lost its last shelf since signing in,
                // or a replica holds it between its own log entry and its grant's. A connection reaches
                // nothing while its user has lost every shelf it was given, or the shelves are gone.
                throw new PermissionDeniedException($"The {NounFor(caller.Kind)} reaches no shelf.");
            }

            ToolHost host = services.GetRequiredService<ToolHost>();

            McpServerPrimitiveCollection<McpServerTool> offered = new McpServerPrimitiveCollection<McpServerTool>();
            foreach (McpServerTool tool in options.ToolCollection ?? new McpServerPrimitiveCollection<McpServerTool>())
            {
                if (tool.Metadata.OfType<ToolNeedsAttribute>().FirstOrDefault() is ToolNeedsAttribute needs
                    && shelves.Any(access => Offers(needs, access, isReplica, host)))
                {
                    offered.Add(tool);
                }
            }

            options.ToolCollection = offered;
            // The configured address, else the one this request came in at, where the agent reached the
            // server; CalledAt is the tools' own rule for where to call it, kept beside them in Mcp.
            Uri server = services.GetRequiredService<PublicAddress>().Configured ?? CallerClientSource.CalledAt(httpContext.Request);
            string release = services.GetRequiredService<IVersionService>().GetRelease().Version;
            options.ServerInstructions = InstructionsFor(caller.Kind, shelves, isReplica, server, release, host);
        }

        /// <summary>What the instructions call the caller.</summary>
        private static string NounFor(ShelfCallerKind kind)
        {
            return kind switch
            {
                ShelfCallerKind.Key => "key",
                ShelfCallerKind.Connection => "connection",
                _ => throw new InvalidOperationException($"/mcp serves no {kind} caller."),
            };
        }

        /// <summary>
        /// Whether to offer a tool for one shelf: the program's access there allows what it needs (asked of
        /// <see cref="ShelfAccess"/>, where the rule lives), it reaches the files it works on, and on a
        /// replica it only reads and changes nothing, since <c>ReplicaReadOnlyFilter</c> refuses anything
        /// else there.
        /// </summary>
        internal static bool Offers(ToolNeedsAttribute needs, ShelfAccess access, bool isReplica, ToolHost host)
        {
            if (needs.LocalFilesOnly && !host.ReachesLocalFiles)
            {
                return false;
            }

            ShelfOperation operation = OperationOf(needs.Need);
            return access.Allows(operation) && (!isReplica || (operation == ShelfOperation.Read && !needs.ChangesShelf));
        }

        private static ShelfOperation OperationOf(ToolNeed need)
        {
            return need switch
            {
                ToolNeed.Read => ShelfOperation.Read,
                ToolNeed.Add => ShelfOperation.Add,
                ToolNeed.Write => ShelfOperation.Write,
                // Admins only, which no program is: creating a shelf is beyond any key, and an admin's connection never administers.
                ToolNeed.Admin => ShelfOperation.Administer,
                _ => throw new InvalidOperationException($"No shelf operation is defined for a tool that needs {need}."),
            };
        }

        /// <param name="kind">The caller: a key, or a connection. A connection's agent never holds its token, so its instructions carry no command that sends one.</param>
        /// <param name="shelves">The caller's access to each shelf it reaches (at least one), whose permission the instructions name and which decides the ways in shown, as it decides the tools offered.</param>
        /// <param name="server">The server's root, ending in <c>/</c>, for the curl commands.</param>
        /// <param name="release">The release the server runs, which every caller here may know, since each holds a key or is a user's connection.</param>
        /// <param name="host">Where the tools run.</param>
        internal static string InstructionsFor(ShelfCallerKind kind, IReadOnlyList<ShelfAccess> shelves, bool isReplica, Uri server, string release, ToolHost host)
        {
            string noun = NounFor(kind);
            bool oneShelf = shelves.Count == 1;
            string reach = oneShelf
                ? $"""The {noun} reaches one shelf, "{shelves[0].Shelf.Name}", which every tool works on when you leave shelf out."""
                : $"The {noun} reaches these shelves; give every tool the shelf to work on:\n"
                    + string.Join("\n", shelves.Select(access => $"""- "{access.Shelf.Name}": {PermissionNames.Of(access.Permission)}"""));
            string offer = isReplica
                ? "This server is a replica, a read-only copy of another, so only the tools that need read access are offered: they read, and make, list and revoke this server's own links."
                : oneShelf
                    ? $"The {noun}'s access is {PermissionNames.Of(shelves[0].Permission)}, and only the tools it allows are offered."
                    : "The tools any of those accesses allows are offered; a shelf whose access does not allow one refuses it (permission_denied).";

            ShelfAccess? storing = isReplica ? null : shelves.FirstOrDefault(access => access.AllowsStore(overwrite: false));
            string files = storing != null
                ? "The server cannot reach your files: give upload_file the contents as text or base64, and\nread with download_file or a share link."
                : "The server cannot reach your files: read with download_file or a share link.";

            (string reachedThrough, string bigFiles) = kind == ShelfCallerKind.Connection
                ? ("through a connection its user\napproved, which acts as them on the shelves they gave it", ConnectionBigFiles(storing != null))
                : ("with a shelf key", KeyBigFiles(shelves, storing, oneShelf, server));

            return $"""
                {ToolInstructions.For(host)}

                This server is the ByteShelf server itself, release {release}, reached {reachedThrough}. {reach}
                {offer}
                {files}

                {bigFiles}
                """;
        }

        /// <summary>A connection's way with a large file: links, since its agent never holds the connection's token.</summary>
        private static string ConnectionBigFiles(bool stores)
        {
            return stores
                ? "For a file larger than upload_file or download_file takes, create_upload_link makes a link a shell stores\nit through (curl -T) and share one it fetches it from (curl -o), neither needing a credential;\nboth act as this connection and stop working when it ends."
                : "For a file larger than download_file takes, share makes a link a shell fetches it from (curl -o)\nwithout a credential; it acts as this connection and stops working when it ends.";
        }

        /// <summary>A key's way with a large file: streaming it through the API with the key, or else a link.</summary>
        private static string KeyBigFiles(IReadOnlyList<ShelfAccess> shelves, ShelfAccess? storing, bool oneShelf, Uri server)
        {
            string download = $"""  curl -fsS -H "Authorization: Bearer $BYTESHELF_KEY" -o q3.pdf "{ContentUrl(server, shelves[0].Shelf.Name)}" """.TrimEnd();
            string streaming;
            if (storing != null)
            {
                bool overwrites = storing.AllowsStore(overwrite: true);
                string onShelf = oneShelf ? string.Empty : $" on \"{storing.Shelf.Name}\"";
                streaming = $"""
                    {"  "}curl -fsS -H "Authorization: Bearer $BYTESHELF_KEY" -T ./q3.pdf "{ContentUrl(server, storing.Shelf.Name)}"
                    {download}
                    The first stores{onShelf} ({(overwrites ? "add &overwrite=true to replace a file" : "never over a file already there")}), the second saves.
                    Without the key, create_upload_link and share make links that need none.
                    """;
            }
            else
            {
                streaming = $"""
                    {download}
                    Without the key, share makes a link that needs none.
                    """;
            }

            return $"""
                A shell that holds the key (here in $BYTESHELF_KEY) can stream a file of any size through
                the API instead, the path URL-encoded{(oneShelf ? string.Empty : ", on any of its shelves by name in the URL")}:
                {streaming}
                """;
        }

        private static string ContentUrl(Uri server, string shelf)
        {
            return $"{server.AbsoluteUri}{ShelfControllerBase.ShelfRoute.Replace("{shelf}", shelf, StringComparison.Ordinal)}/content?path=/reports/q3.pdf";
        }
    }
}
