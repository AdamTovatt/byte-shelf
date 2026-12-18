using System.Data.Common;
using ByteShelf.Server.Shared.Database;
using ByteShelf.Server.Tests.TestUtilities;
using EasyReasy.Database.Mapping;

namespace ByteShelf.Server.Tests.Shared
{
    /// <summary>What a migration run applies and logs, and how the migrations must be named and written.</summary>
    public sealed class DatabaseMigratorTests
    {
        [Fact]
        public async Task RunMigrations_OnADatabaseBeforeV0015_LogsEachScriptItAppliesByNameInOrder()
        {
            await using TestRoot old = TestRoot.CreateBefore("v0015");
            IReadOnlyList<string> pending = PendingMigrations(old.Root.Database);
            RecordingLogger logger = new RecordingLogger();

            DatabaseMigrator.RunMigrations(old.Root.Database, logger);

            Assert.Equal("Applied the migration v0015_add_plugin_metadata.", logger.Messages[0]);
            Assert.Equal(pending.Select(name => $"Applied the migration {name}."), logger.Messages);
        }

        [Fact]
        public async Task RunMigrations_OnAnUpToDateDatabase_LogsOnlyThatItIsUpToDate()
        {
            await using TestRoot root = TestRoot.Create();
            RecordingLogger logger = new RecordingLogger();

            DatabaseMigrator.RunMigrations(root.Root.Database, logger);

            Assert.Equal(["Database is up to date."], logger.Messages);
        }

        /// <summary>The scripts before the one that fails stay applied, so the log says so before the run throws.</summary>
        [Fact]
        public async Task RunMigrations_AScriptFails_ThrowsNamingItAfterLoggingThoseAppliedBeforeIt()
        {
            await using TestRoot old = TestRoot.CreateBefore("v0015");
            await using (DbConnection connection = await old.Root.Database.OpenConnectionAsync())
            {
                // v0016 creates this table, so it fails once v0015 has gone in.
                await connection.ExecuteAsync("CREATE TABLE derived_size (sha256 TEXT)");
            }

            RecordingLogger logger = new RecordingLogger();

            InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => DatabaseMigrator.RunMigrations(old.Root.Database, logger));

            Assert.Contains("v0016_add_derived_size", thrown.Message, StringComparison.Ordinal);
            Assert.Equal(["Applied the migration v0015_add_plugin_metadata."], logger.Messages);
        }

        /// <summary>
        /// Every run drops the database's views and triggers before the migrations and makes them anew from Schema/*.sql
        /// after them, so one a migration made would not last, and one a migration used would not be there.
        /// </summary>
        [Fact]
        public async Task Migrations_MakeNoViewOrTrigger()
        {
            await using TestRoot root = TestRoot.CreateMigrationsOnly();
            await using DbConnection connection = await root.Root.Database.OpenConnectionAsync();

            Assert.Empty(await connection.QueryAsync<string>("SELECT name FROM sqlite_master WHERE type IN ('view', 'trigger')"));
        }

        /// <summary>
        /// Every script embedded from Migrations is one a run takes, named as the journal of every database a server
        /// migrated holds the ones it applied, so none is passed over or runs again: by its resource name, namespace and
        /// all, as v0001's shows. The name after the namespace holds no dot, as the loader would pass over such a script,
        /// and starts with a four-digit number, as DbUp and <see cref="TestMigrations.Before"/> order migrations by plain
        /// string comparison.
        /// </summary>
        [Fact]
        public void EmbeddedMigrations_AreEveryMigrationScriptNamedAsEveryJournalHoldsThem()
        {
            List<string> resources = typeof(DatabaseMigrator).Assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith("ByteShelf.Server.Migrations.", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .ToList();

            IEnumerable<string> migrations = DatabaseMigrator.EmbeddedMigrations().Select(script => script.Name).Order(StringComparer.Ordinal);

            Assert.Contains("ByteShelf.Server.Migrations.v0001_create_auth_tables.sql", resources);
            Assert.All(resources, name => Assert.Matches(@"^ByteShelf\.Server\.Migrations\.v\d{4}_[^.]+\.sql$", name));
            Assert.Equal(resources, migrations);
        }

        /// <summary>The names of the migrations a run on <paramref name="database"/> would apply, in the order it would.</summary>
        private static IReadOnlyList<string> PendingMigrations(DatabaseFile database)
        {
            using DbConnection connection = database.OpenConnection();
            return DatabaseMigrator.Upgrader(connection, DatabaseMigrator.EmbeddedMigrations()).GetScriptsToExecute().Select(script => DatabaseMigrator.MigrationName(script.Name)).ToList();
        }
    }
}
