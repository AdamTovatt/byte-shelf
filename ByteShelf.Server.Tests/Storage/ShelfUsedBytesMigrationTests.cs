using System.Data.Common;
using ByteShelf.Server.Shared.Database;
using ByteShelf.Server.Tests.TestUtilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace ByteShelf.Server.Tests.Storage
{
    /// <summary>
    /// Migration v0022 on a database made before it, whose shelves keep no used bytes of their own: the start that runs it
    /// sets them from the rows there.
    /// </summary>
    public sealed class ShelfUsedBytesMigrationTests : IAsyncLifetime
    {
        private static readonly Guid Docs = Guid.Parse("10000000-0000-0000-0000-000000000001");
        private static readonly Guid Photos = Guid.Parse("10000000-0000-0000-0000-000000000002");
        private static readonly Guid Empty = Guid.Parse("10000000-0000-0000-0000-000000000003");

        /// <summary>Contents on both shelves, on docs live and in the trash; contents on docs alone; contents no file holds.</summary>
        private static readonly string Shared = new string('a', 64);
        private static readonly string DocsOnly = new string('b', 64);
        private static readonly string Unheld = new string('c', 64);

        private TestRoot _old = null!;

        public async Task InitializeAsync()
        {
            _old = TestRoot.CreateBefore("v0022");
            await using DbConnection connection = await _old.Root.Database.OpenConnectionAsync();
            foreach (Guid shelf in new[] { Docs, Photos, Empty })
            {
                await TestShelfRows.InsertShelfAsync(connection, shelf);
            }

            await TestShelfRows.InsertFileAsync(connection, Docs, "a.txt", 3, Shared);
            await TestShelfRows.InsertFileAsync(connection, Docs, "b.txt", 5, Shared, trashed: true);
            await TestShelfRows.InsertFileAsync(connection, Docs, "c.txt", 7, DocsOnly);
            await TestShelfRows.InsertFileAsync(connection, Photos, "a.txt", 3, Shared);
            await TestShelfRows.InsertDerivedSizeAsync(connection, Shared, "thumbnail", 11);
            await TestShelfRows.InsertDerivedSizeAsync(connection, Shared, "preview", 13);
            await TestShelfRows.InsertDerivedSizeAsync(connection, DocsOnly, "thumbnail", 17);
            await TestShelfRows.InsertDerivedSizeAsync(connection, Unheld, "thumbnail", 100);
        }

        public async Task DisposeAsync()
        {
            await _old.DisposeAsync();
        }

        [Fact]
        public async Task Migrate_EachShelf_KeepsTheBytesItsFileRowsTakeWithWhatWasMadeOfThem()
        {
            DatabaseMigrator.RunMigrations(_old.Root.Database, NullLogger.Instance);

            long docs = 3 + 5 + 7 + (2 * (11 + 13)) + 17;
            long photos = 3 + 11 + 13;
            await TestShelfUsedBytes.AssertUsedBytesAsync(TestMigrations.ShelvesOf(_old.Root.Database), (Docs, docs), (Photos, photos), (Empty, 0));
        }
    }
}
