using System.Globalization;

namespace ByteShelf.Server.ChangeLog.Models
{
    /// <summary>
    /// One recorded change: the entity's type and id, what was done, and the entity's whole state
    /// afterwards as JSON, or null once the entity is gone; and for the removal of a row that goes with another
    /// (<see cref="ChangeEntityType.Owned"/>), that owner, which its gone state no longer names.
    /// </summary>
    public class ChangeLogEntry
    {
        public required long Sequence { get; init; }
        public required string EntityType { get; init; }
        public required Guid EntityId { get; init; }
        public required string Action { get; init; }
        public string? Payload { get; init; }

        /// <summary>
        /// On a removal of a row another owns (<see cref="ChangeEntityType.Owned"/>), its owner's id, as the reaction
        /// taken back names its file; null on every other entry. Written as the row goes
        /// (<see cref="Repositories.IChangeLogRepository.DeleteAndLogAsync"/>).
        /// </summary>
        public Guid? OwnerId { get; init; }
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>
        /// Tells this entry from another given the same sequence, as by a primary restored from a backup
        /// that reuses the numbers it lost: the entity and the instant, to the tick.
        /// </summary>
        public string GetFingerprint()
        {
            return string.Create(CultureInfo.InvariantCulture, $"{EntityType}:{EntityId:N}:{CreatedAt.UtcTicks}");
        }
    }
}
