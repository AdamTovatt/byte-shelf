using System.Data.Common;
using ByteShelf.Server.Shared.Database;
using ByteShelf.Server.Tests.TestUtilities;
using DbUp.Engine;
using EasyReasy.Database.Mapping;
using Microsoft.Extensions.Logging.Abstractions;

namespace ByteShelf.Server.Tests.Storage
{
    /// <summary>
    /// The triggers that keep shelves' used bytes and the count they answer to, which the migrator makes anew from
    /// Schema/shelf_used_bytes.sql at every start, once the migrations, which meet none of them, are done.
    /// </summary>
    public sealed class ShelfUsedBytesSchemaTests : IAsyncLifetime
    {
        private static readonly Guid Docs = Guid.Parse("10000000-0000-0000-0000-000000000001");
        private static readonly Guid Photos = Guid.Parse("10000000-0000-0000-0000-000000000002");
        private static readonly string Contents = new string('a', 64);

        /// <summary>What docs takes: a live and a trashed row of the contents, each counting their thumbnail.</summary>
        private const long Counted = 3 + 5 + (2 * 11);

        private TestRoot _root = null!;

        public async Task InitializeAsync()
        {
            _root = TestRoot.Create();
            await using DbConnection connection = await _root.Root.Database.OpenConnectionAsync();
            await TestShelfRows.InsertShelfAsync(connection, Docs);
            await TestShelfRows.InsertFileAsync(connection, Docs, "a.txt", 3, Contents);
            await TestShelfRows.InsertFileAsync(connection, Docs, "b.txt", 5, Contents, trashed: true);
            await TestShelfRows.InsertDerivedSizeAsync(connection, Contents, "thumbnail", 11);
        }

        public async Task DisposeAsync()
        {
            await _root.DisposeAsync();
        }

        /// <summary>A trigger gone, and the write it missed, are back once the server starts again.</summary>
        [Fact]
        public async Task RunMigrations_OnAnUpToDateDatabase_MakesTheTriggersAnewAndCountsWhatTheyMissed()
        {
            await using (DbConnection connection = await _root.Root.Database.OpenConnectionAsync())
            {
                await connection.ExecuteAsync("DROP TRIGGER file_used_bytes_insert");
                await TestShelfRows.InsertFileAsync(connection, Docs, "c.txt", 7, Contents);
            }

            DatabaseMigrator.RunMigrations(_root.Root.Database, NullLogger.Instance);

            await AssertUsedBytesAsync(Counted + 7 + 11);
            await using (DbConnection connection = await _root.Root.Database.OpenConnectionAsync())
            {
                await TestShelfRows.InsertFileAsync(connection, Docs, "d.txt", 1, Contents);
            }

            await AssertUsedBytesAsync(Counted + 7 + 11 + 1 + 11);
        }

        /// <summary>
        /// No write path moves a row to another shelf but a replica's upsert, which names every column; an update naming
        /// the shelf alone counts the row on its new shelf all the same.
        /// </summary>
        [Fact]
        public async Task FileRowUpdate_NamingItsShelfAlone_CountsItOnTheNewShelfInstead()
        {
            await using (DbConnection connection = await _root.Root.Database.OpenConnectionAsync())
            {
                await TestShelfRows.InsertShelfAsync(connection, Photos);
                await connection.ExecuteAsync(
                    "UPDATE file SET shelf_id = @Photos, directory_id = @Photos WHERE shelf_id = @Docs AND deleted_at IS NULL",
                    new { Photos, Docs });
            }

            await TestShelfUsedBytes.AssertUsedBytesAsync(TestMigrations.ShelvesOf(_root.Root.Database), (Docs, 5 + 11), (Photos, 3 + 11));
        }

        /// <summary>
        /// The drop and the remaking are one transaction, so a schema script that fails leaves the triggers as they were,
        /// and the error names it: here a table holds the name the view takes.
        /// </summary>
        [Fact]
        public async Task RunMigrations_ASchemaScriptFails_ThrowsNamingItAndLeavesTheTriggersAsTheyWere()
        {
            IReadOnlyList<string> triggers;
            await using (DbConnection connection = await _root.Root.Database.OpenConnectionAsync())
            {
                triggers = await TriggersAsync(connection);
                Assert.NotEmpty(triggers);
                await connection.ExecuteAsync("DROP VIEW shelf_used_bytes_recount");
                await connection.ExecuteAsync("CREATE TABLE shelf_used_bytes_recount (shelf_id TEXT)");
            }

            InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => DatabaseMigrator.RunMigrations(_root.Root.Database, NullLogger.Instance));

            Assert.Contains("Schema.shelf_used_bytes.sql", thrown.Message, StringComparison.Ordinal);
            await using (DbConnection connection = await _root.Root.Database.OpenConnectionAsync())
            {
                Assert.Equal(triggers, await TriggersAsync(connection));
            }
        }

        /// <summary>
        /// Later migrations rebuild derived_size as v0017 did, for a kind it did not take, and file as one changing a check
        /// of it would: SQLite refuses to rename a table into the place of one a trigger names, so neither could run
        /// while the triggers were there.
        /// </summary>
        [Fact]
        public async Task RunMigrations_LaterMigrationsRebuildingDerivedSizeAndFile_RunAndTheTriggersCountAfter()
        {
            RecordingLogger logger = new RecordingLogger();

            DatabaseMigrator.RunMigrations(_root.Root.Database, logger, [.. DatabaseMigrator.EmbeddedMigrations(), RebuildDerivedSize(), await RebuildFileAsync()]);

            Assert.Equal(["Applied the migration v9001_rebuild_derived_size.", "Applied the migration v9002_rebuild_file."], logger.Messages);
            await AssertUsedBytesAsync(Counted);
            await using (DbConnection connection = await _root.Root.Database.OpenConnectionAsync())
            {
                await TestShelfRows.InsertDerivedSizeAsync(connection, Contents, "hologram", 100);
            }

            await AssertUsedBytesAsync(Counted + (2 * 100));
        }

        private Task AssertUsedBytesAsync(long bytes)
        {
            return TestShelfUsedBytes.AssertUsedBytesAsync(TestMigrations.ShelvesOf(_root.Root.Database), (Docs, bytes));
        }

        private static async Task<IReadOnlyList<string>> TriggersAsync(DbConnection connection)
        {
            return (await connection.QueryAsync<string>("SELECT name FROM sqlite_master WHERE type = 'trigger' ORDER BY name")).ToList();
        }

        private static SqlScript RebuildDerivedSize()
        {
            return LaterMigration("v9001_rebuild_derived_size", @"
                CREATE TABLE derived_size_new (
                    sha256 TEXT NOT NULL CHECK (length(sha256) = 64),
                    kind TEXT NOT NULL CHECK (kind IN ('thumbnail', 'preview', 'full', 'agent', 'stream', 'hologram')),
                    size_bytes INTEGER NOT NULL CHECK (size_bytes >= 0),
                    PRIMARY KEY (sha256, kind)
                ) WITHOUT ROWID;

                INSERT INTO derived_size_new (sha256, kind, size_bytes)
                SELECT sha256, kind, size_bytes
                FROM derived_size;

                DROP TABLE derived_size;

                ALTER TABLE derived_size_new RENAME TO derived_size;");
        }

        /// <summary>Makes file anew as it stands, with its indexes.</summary>
        private async Task<SqlScript> RebuildFileAsync()
        {
            await using DbConnection connection = await _root.Root.Database.OpenConnectionAsync();
            string table = await connection.QuerySingleAsync<string>("SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'file'");
            IEnumerable<string> indexes = await connection.QueryAsync<string>("SELECT sql FROM sqlite_master WHERE type = 'index' AND tbl_name = 'file' AND sql IS NOT NULL");
            Assert.StartsWith("CREATE TABLE file (", table, StringComparison.Ordinal);

            return LaterMigration("v9002_rebuild_file", $@"
                {table.Replace("CREATE TABLE file (", "CREATE TABLE file_new (", StringComparison.Ordinal)};

                INSERT INTO file_new SELECT * FROM file;

                DROP TABLE file;

                ALTER TABLE file_new RENAME TO file;

                {string.Join(";\n", indexes)};");
        }

        /// <summary>A migration named as the embedded ones are, which runs after them.</summary>
        private static SqlScript LaterMigration(string name, string contents)
        {
            return new SqlScript($"{typeof(DatabaseMigrator).Assembly.GetName().Name}.Migrations.{name}.sql", contents);
        }
    }
}
