using ByteShelf.Server.ChangeLog.Models;
using ByteShelf.Server.ChangeLog.Repositories;
using ByteShelf.Server.Shared.Database;
using ByteShelf.Server.Storage.Repositories;
using DbUp.Engine;
using EasyReasy.Database;

namespace ByteShelf.Server.Tests.TestUtilities
{
    /// <summary>Makes and reads the databases a migration test starts from (<see cref="TestRoot.CreateBefore"/>).</summary>
    internal static class TestMigrations
    {
        /// <summary>The migrations this build carries before <paramref name="first"/>, as "v0015": what a server before it ran.</summary>
        public static IEnumerable<SqlScript> Before(string first)
        {
            return DatabaseMigrator.EmbeddedMigrations().Where(script => string.CompareOrdinal(DatabaseMigrator.MigrationName(script.Name), first) < 0);
        }

        /// <summary>The change log's entries in <paramref name="database"/>, oldest first.</summary>
        public static Task<IReadOnlyList<ChangeLogEntry>> ReadLogAsync(DatabaseFile database)
        {
            return new ChangeLogRepository(database, new DbSessionFactory(database)).GetAfterAsync(0, 1000);
        }

        /// <summary>The shelves in <paramref name="database"/>, as the server reads them.</summary>
        public static ShelfRepository ShelvesOf(DatabaseFile database)
        {
            DbSessionFactory sessions = new DbSessionFactory(database);
            return new ShelfRepository(database, sessions, new ChangeLogRepository(database, sessions));
        }
    }
}
