using System.Data;
using System.Data.Common;
using System.Reflection;
using ByteShelf.Server.Shared.Root;
using DbUp;
using DbUp.Builder;
using DbUp.Engine;
using DbUp.Helpers;
using DbUp.Sqlite.Helpers;

namespace ByteShelf.Server.Shared.Database
{
    public static class DatabaseMigrator
    {
        /// <summary>
        /// Applies the embedded <c>Migrations/*.sql</c> scripts to <paramref name="database"/>,
        /// each in its own transaction, and puts it in WAL mode (a setting SQLite keeps in the file, so once
        /// is enough). Logs each script the run applied, in order, or that none was needed. A script that fails
        /// throws, naming it, after those applied before it are logged: they stay applied, and the next run
        /// starts from the one that failed.
        /// </summary>
        /// <remarks>
        /// The database's views and triggers are no migration's. Once the migrations are done, every run makes them anew
        /// from the embedded <c>Schema/*.sql</c> scripts, in one transaction that first drops every one and ends with each
        /// script setting what its triggers keep from the rows as they are; so an edit to a schema script takes effect at
        /// the next start, and no write lands between the drop and the remaking. A run with migrations pending drops them
        /// before those too, so a migration that rebuilds a table (the one way SQLite changes a <c>CHECK</c>) meets none
        /// that name it: no migration may make a view or a trigger, or use one. A run whose migrations fail leaves them
        /// dropped until one succeeds; nothing starts on a database left so.
        /// </remarks>
        public static void RunMigrations(DatabaseFile database, ILogger logger)
        {
            RunMigrations(database, logger, EmbeddedMigrations());
        }

        /// <inheritdoc cref="RunMigrations(DatabaseFile, ILogger)"/>
        /// <param name="migrations">The migrations to run: <see cref="EmbeddedMigrations"/>, or for a test some of them, or more.</param>
        internal static void RunMigrations(DatabaseFile database, ILogger logger, IEnumerable<SqlScript> migrations)
        {
            using DbConnection connection = database.OpenConnection();

            UpgradeEngine upgrader = Upgrader(connection, migrations);
            if (upgrader.IsUpgradeRequired())
            {
                RunSchema(SchemaUpgrader(connection, dropOnly: true));
            }

            DatabaseUpgradeResult result = upgrader.PerformUpgrade();

            foreach (SqlScript script in result.Scripts)
            {
                logger.LogInformation("Applied the migration {Migration}.", MigrationName(script.Name));
            }

            if (!result.Successful)
            {
                throw new InvalidOperationException($"Error when performing database upgrade, failing on script: {result.ErrorScript?.Name ?? "(null)"} with error {result.Error}");
            }

            RunSchema(SchemaUpgrader(connection, dropOnly: false));

            using (DbCommand command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA journal_mode=WAL;";
                command.ExecuteNonQuery();
            }

            if (!result.Scripts.Any())
            {
                logger.LogInformation("Database is up to date.");
            }
        }

        /// <summary>
        /// Opens the root at <paramref name="rootPath"/>, making it when it is missing, and migrates its
        /// database: <c>--migrate-only</c>, and the server's commands that may make a root.
        /// </summary>
        public static RootFolder MigrateRoot(string rootPath, ILogger logger)
        {
            RootFolder root = RootFolder.Open(rootPath);
            RunMigrations(root.Database, logger);
            return root;
        }

        /// <summary>
        /// Whether every migration this build carries has run on <paramref name="database"/>, without changing
        /// it: for work beside a running server, which must not upgrade the database under it.
        /// </summary>
        public static bool IsUpToDate(DatabaseFile database)
        {
            using DbConnection connection = database.OpenConnection();
            return !Upgrader(connection, EmbeddedMigrations()).IsUpgradeRequired();
        }

        /// <summary>
        /// The migrations this build carries, the embedded <c>Migrations/*.sql</c> scripts, each named by its resource
        /// name, as the journal holds the ones a run applied: "ByteShelf.Server.Migrations.v0001_create_auth_tables.sql".
        /// </summary>
        internal static IReadOnlyList<SqlScript> EmbeddedMigrations()
        {
            return EmbeddedScripts("Migrations");
        }

        /// <param name="migrations">The migrations to run, by name, each in its own transaction, unless the journal holds it.</param>
        internal static UpgradeEngine Upgrader(DbConnection connection, IEnumerable<SqlScript> migrations)
        {
            return DeployChanges.To
                .SqliteDatabase(new SharedConnection(connection))
                .WithScripts(migrations)
                .WithTransactionPerScript()
                .LogToNowhere()
                .Build();
        }

        /// <summary>
        /// The engine for the views and triggers, journaled nowhere, so it runs every script at every start, in one
        /// transaction: it drops every view and trigger, and then, unless <paramref name="dropOnly"/>, runs the embedded
        /// <c>Schema/*.sql</c> scripts by name.
        /// </summary>
        private static UpgradeEngine SchemaUpgrader(DbConnection connection, bool dropOnly)
        {
            UpgradeEngineBuilder builder = DeployChanges.To
                .SqliteDatabase(new SharedConnection(connection))
                .WithScript("drop_views_and_triggers", new DropViewsAndTriggers(), new SqlScriptOptions { RunGroupOrder = DbUpDefaults.DefaultRunGroupOrder - 1 });

            if (!dropOnly)
            {
                builder = builder.WithScripts(EmbeddedScripts("Schema"));
            }

            return builder
                .JournalTo(new NullJournal())
                .WithTransaction()
                .LogToNowhere()
                .Build();
        }

        private static void RunSchema(UpgradeEngine schemaUpgrader)
        {
            DatabaseUpgradeResult result = schemaUpgrader.PerformUpgrade();
            if (!result.Successful)
            {
                throw new InvalidOperationException($"Error when making the views and triggers, failing on script: {result.ErrorScript?.Name ?? "(null)"} with error {result.Error}");
            }
        }

        /// <summary>The scripts embedded from the project's <paramref name="folder"/>, each named by its resource name.</summary>
        private static IReadOnlyList<SqlScript> EmbeddedScripts(string folder)
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            List<SqlScript> scripts = [];
            foreach (string resourceName in assembly.GetManifestResourceNames())
            {
                string[] parts = resourceName.Split('.');
                if (parts.Length >= 3 && parts[^3] == folder && parts[^1] == "sql")
                {
                    using Stream stream = assembly.GetManifestResourceStream(resourceName)!;
                    scripts.Add(SqlScript.FromStream(resourceName, stream));
                }
            }

            return scripts;
        }

        /// <summary>
        /// Drops every view and trigger, the triggers first, as they may use the views. DbUp asks for the script inside the
        /// transaction it then runs it in, so it drops what is there.
        /// </summary>
        private sealed class DropViewsAndTriggers : IScript
        {
            public string ProvideScript(Func<IDbCommand> dbCommandFactory)
            {
                List<string> drops = [];
                using IDbCommand command = dbCommandFactory();
                command.CommandText = "SELECT type, name FROM sqlite_master WHERE type IN ('trigger', 'view') ORDER BY type = 'view', name";
                using IDataReader reader = command.ExecuteReader();
                while (reader.Read())
                {
                    drops.Add($"DROP {reader.GetString(0).ToUpperInvariant()} \"{reader.GetString(1).Replace("\"", "\"\"", StringComparison.Ordinal)}\";");
                }

                return string.Join('\n', drops);
            }
        }

        /// <summary>A script's name without its namespace and <c>.sql</c>: "v0001_create_auth_tables".</summary>
        internal static string MigrationName(string scriptName)
        {
            return scriptName.Split('.')[^2];
        }
    }
}
