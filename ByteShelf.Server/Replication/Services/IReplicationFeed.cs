using ByteShelf.Server.Replication.Models;

namespace ByteShelf.Server.Replication.Services
{
    /// <summary>What a primary serves its replicas: its change log, a whole copy read from it, and files' bytes.</summary>
    public interface IReplicationFeed
    {
        /// <summary>The most entries one page holds.</summary>
        public const int MaxPageSize = 1000;

        /// <summary>
        /// The most bytes of UTF-8 the payloads of one page's entries hold together, unless one alone holds
        /// more. An entry may carry a plugin's document of 64 KiB, and both servers hold a whole page.
        /// </summary>
        public const long MaxPagePayloadBytes = 4 * 1024 * 1024;

        /// <summary>
        /// How long after a replica was last seen a request for a file's bytes records it as seen again: under the
        /// shortest silence that alerts (<see cref="ReplicationOptions.MinAlertAfterMinutes"/>), so a replica fetching
        /// files never looks silent.
        /// </summary>
        public static readonly TimeSpan SeenInterval = TimeSpan.FromMinutes(1);

        /// <summary>
        /// The log after <paramref name="afterSequence"/>, which is also how far <paramref name="replica"/>
        /// has applied it, so this records that. A replica behind something compaction dropped, ahead of the
        /// log, or whose last entry (<paramref name="afterFingerprint"/>) the log no longer holds under that
        /// number, is told to take a copy instead.
        /// </summary>
        Task<ChangeFeedPage> GetChangesAsync(Replica replica, long afterSequence, string? afterFingerprint, int limit);

        /// <summary>
        /// A page of a whole copy: the newest entry of every entity after <paramref name="afterSequence"/>,
        /// its state, or its removal once it no longer exists. Records that <paramref name="replica"/> is
        /// copying, so it is not counted behind meanwhile.
        /// </summary>
        Task<ChangeFeedPage> GetCopyAsync(Replica replica, long afterSequence, int limit);

        /// <summary>
        /// Where the bytes of a file (live or in the trash) are, while they are still
        /// <paramref name="sha256"/>; null once it has been purged or its contents swapped for others.
        /// Records that <paramref name="replica"/> was seen, as a copy may fetch files for long between pages, unless the
        /// replica as the request found it was seen less than <see cref="SeenInterval"/> ago.
        /// </summary>
        Task<string?> GetObjectPathAsync(Replica replica, Guid fileId, string sha256);
    }
}
