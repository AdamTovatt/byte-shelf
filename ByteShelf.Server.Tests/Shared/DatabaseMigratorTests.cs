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

        /// <summary>
        /// Deleting a row has SQLite check every foreign key that points at its table by looking up child rows by the
        /// child columns, through the query planner, so each needs an index the planner uses for them, or every delete
        /// scans the child table while it holds the write lock. The planner is the oracle: a partial index serves only
        /// where the lookup implies its WHERE, and one on more columns only where they lead.
        /// </summary>
        [Fact]
        public async Task Migrations_IndexEveryForeignKeysChildColumns()
        {
            await using TestRoot root = TestRoot.Create();

            Assert.Empty(await ScannedForeignKeysAsync(root.Root.Database));
        }

        /// <summary>Before v0023 the purge's deletes of directories scanned file and directory for each one.</summary>
        [Fact]
        public async Task ScannedForeignKeys_BeforeV0023_AreTheDirectoryOnes()
        {
            await using TestRoot old = TestRoot.CreateBefore("v0023");

            Assert.Equal(["directory (parent_id)", "directory (shelf_id)", "file (directory_id)"], await ScannedForeignKeysAsync(old.Root.Database));
        }

        /// <summary>Every foreign key in <paramref name="database"/> whose child rows SQLite finds by scanning the table, as "file (directory_id)".</summary>
        private static async Task<IReadOnlyList<string>> ScannedForeignKeysAsync(DatabaseFile database)
        {
            await using DbConnection connection = await database.OpenConnectionAsync();
            IEnumerable<ForeignKeyColumn> columns = await connection.QueryAsync<ForeignKeyColumn>(@"
                SELECT m.name AS child, f.id AS foreign_key, f.seq AS position, f.""from"" AS from_column
                FROM sqlite_master m, pragma_foreign_key_list(m.name) f
                WHERE m.type = 'table'");

            List<string> scanned = new List<string>();
            foreach (IGrouping<(string Child, long ForeignKey), ForeignKeyColumn> foreignKey in columns.GroupBy(column => (column.Child, column.ForeignKey)))
            {
                List<string> from = foreignKey.OrderBy(column => column.Position).Select(column => column.FromColumn).ToList();
                IReadOnlyList<string> plan = await ReadLookupPlanAsync(connection, foreignKey.Key.Child, from);

                Assert.NotEmpty(plan);
                if (plan.Any(step => step.StartsWith("SCAN ", StringComparison.Ordinal)))
                {
                    scanned.Add($"{foreignKey.Key.Child} ({string.Join(", ", from)})");
                }
            }

            return scanned.Order(StringComparer.Ordinal).ToList();
        }

        /// <summary>The steps of SQLite's plan for finding the rows of <paramref name="table"/> by a value of each of <paramref name="columns"/>.</summary>
        private static async Task<IReadOnlyList<string>> ReadLookupPlanAsync(DbConnection connection, string table, IReadOnlyList<string> columns)
        {
            using DbCommand command = connection.CreateCommand();
            List<string> conditions = new List<string>();
            for (int i = 0; i < columns.Count; i++)
            {
                conditions.Add($"\"{columns[i]}\" = @p{i}");
                DbParameter parameter = command.CreateParameter();
                parameter.ParameterName = $"@p{i}";
                parameter.Value = "0";
                command.Parameters.Add(parameter);
            }

            command.CommandText = $"EXPLAIN QUERY PLAN SELECT 1 FROM \"{table}\" WHERE {string.Join(" AND ", conditions)}";

            List<string> plan = new List<string>();
            await using DbDataReader reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                plan.Add(reader.GetString(reader.GetOrdinal("detail")));
            }

            return plan;
        }

        /// <summary>The names of the migrations a run on <paramref name="database"/> would apply, in the order it would.</summary>
        private static IReadOnlyList<string> PendingMigrations(DatabaseFile database)
        {
            using DbConnection connection = database.OpenConnection();
            return DatabaseMigrator.Upgrader(connection, DatabaseMigrator.EmbeddedMigrations()).GetScriptsToExecute().Select(script => DatabaseMigrator.MigrationName(script.Name)).ToList();
        }

        private sealed class ForeignKeyColumn
        {
            public string Child { get; set; } = string.Empty;
            public long ForeignKey { get; set; }
            public long Position { get; set; }
            public string FromColumn { get; set; } = string.Empty;
        }
    }
}
