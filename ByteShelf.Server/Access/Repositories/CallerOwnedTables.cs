using ByteShelf.Server.Access.Models;
using EasyReasy.Database;

namespace ByteShelf.Server.Access.Repositories
{
    /// <summary>
    /// Every table of rows a caller owns (<see cref="ICallerOwnedRows"/>): deleting a user or a key goes through it
    /// before the caller's own row, so no deletion of a caller can leave a table out, and each row's going is logged
    /// rather than left to the foreign key, which a replica would never hear of.
    /// </summary>
    public sealed class CallerOwnedTables
    {
        private readonly IReadOnlyList<ICallerOwnedRows> _tables;

        public CallerOwnedTables(IEnumerable<ICallerOwnedRows> tables)
        {
            _tables = tables.ToList();
        }

        /// <summary>Removes every row <paramref name="caller"/> owns, each logged, for deleting the caller.</summary>
        public async Task DeleteOfCallerAsync(ShelfCallerReference caller, DateTimeOffset at, IDbSession session)
        {
            foreach (ICallerOwnedRows table in _tables)
            {
                await table.DeleteOfCallerAsync(caller, at, session);
            }
        }
    }
}
