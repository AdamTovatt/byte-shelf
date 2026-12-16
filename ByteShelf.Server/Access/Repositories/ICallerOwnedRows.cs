using ByteShelf.Server.Access.Models;
using EasyReasy.Database;

namespace ByteShelf.Server.Access.Repositories
{
    /// <summary>
    /// A table of logged rows that a caller, a user or a key, owns, such as their grants or the reactions they gave:
    /// what every one of them does when its caller is deleted. <see cref="CallerOwnedTables"/> asks each in turn, so a
    /// kind of row a caller owns goes, logged, with its caller by being one of these, and every table that refers to a
    /// user or a key has one (a test checks).
    /// </summary>
    public interface ICallerOwnedRows
    {
        /// <summary>The table, as the schema names it.</summary>
        string Table { get; }

        /// <summary>
        /// Removes every row <paramref name="caller"/> owns here, each logged, in the caller's transaction; nothing for a
        /// kind of caller that owns none here.
        /// </summary>
        Task DeleteOfCallerAsync(ShelfCallerReference caller, DateTimeOffset at, IDbSession session);
    }
}
