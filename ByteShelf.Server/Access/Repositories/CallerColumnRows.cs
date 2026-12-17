using ByteShelf.Server.Access.Models;
using ByteShelf.Server.ChangeLog.Repositories;
using EasyReasy.Database;

namespace ByteShelf.Server.Access.Repositories
{
    /// <summary>
    /// The <see cref="ICallerOwnedRows.DeleteOfCallerAsync"/> of a table that names its owner in one column for each kind
    /// of caller it holds: a grant's user or key, a passkey's or a login's user, a reaction's user or key (called once
    /// for each).
    /// </summary>
    public static class CallerColumnRows
    {
        /// <summary>
        /// Removes the rows of <paramref name="table"/> whose <paramref name="column"/> is <paramref name="caller"/>, each
        /// logged as <paramref name="entityType"/>; nothing when the caller is not of <paramref name="kind"/>.
        /// </summary>
        public static async Task DeleteOfCallerAsync(
            this IChangeLogRepository changeLog,
            string entityType,
            string table,
            string column,
            ShelfCallerKind kind,
            ShelfCallerReference caller,
            DateTimeOffset at,
            IDbSession session)
        {
            if (caller.Kind != kind)
            {
                return;
            }

            await changeLog.DeleteAndLogAsync(entityType, $"DELETE FROM {table} WHERE {column} = @{nameof(caller.Id)}", new { caller.Id }, at, session);
        }
    }
}
