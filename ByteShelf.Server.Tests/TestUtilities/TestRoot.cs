using System.Data.Common;
using ByteShelf.Server.Shared.Database;
using ByteShelf.Server.Shared.Root;
using EasyReasy.Database;
using Microsoft.Extensions.Logging.Abstractions;

namespace ByteShelf.Server.Tests.TestUtilities
{
    /// <summary>
    /// A root folder of a test's own, with a database migrated by the production
    /// <see cref="DatabaseMigrator"/>. The migrations run once per test run into a template that each
    /// root copies, so a fresh database costs a file copy. Roots live under the test output folder and
    /// are deleted on dispose.
    /// </summary>
    public sealed class TestRoot : IAsyncDisposable
    {
        private static readonly string RootsPath = Path.Combine(AppContext.BaseDirectory, "test-roots");
        private static readonly Lazy<string> TemplateDatabasePath = new Lazy<string>(CreateTemplateDatabase);

        private TestRoot(RootFolder root)
        {
            Root = root;
            SessionFactory = new DbSessionFactory(root.Database);
        }

        public RootFolder Root { get; }

        public IDbSessionFactory SessionFactory { get; }

        public static TestRoot Create()
        {
            string templatePath = TemplateDatabasePath.Value;
            RootFolder root = RootFolder.Open(Path.Combine(RootsPath, Guid.NewGuid().ToString("N")));
            File.Copy(templatePath, root.DatabasePath);
            return new TestRoot(root);
        }

        /// <summary>A root whose database is as a server before <paramref name="first"/>, as "v0015", left it: every migration before it has run.</summary>
        public static TestRoot CreateBefore(string first)
        {
            (TestRoot root, DbUp.Engine.DatabaseUpgradeResult result) = CreateMigrated(
                "before-" + first,
                name => string.CompareOrdinal(DatabaseMigrator.MigrationName(name), first) < 0);

            string last = DatabaseMigrator.MigrationName(result.Scripts.Last().Name);
            Assert.StartsWith($"v{int.Parse(first[1..], System.Globalization.CultureInfo.InvariantCulture) - 1:D4}_", last, StringComparison.Ordinal);
            return root;
        }

        /// <summary>A root whose database every migration has run on, without the views and triggers <see cref="DatabaseMigrator.RunMigrations(DatabaseFile, Microsoft.Extensions.Logging.ILogger)"/> makes after them.</summary>
        public static TestRoot CreateMigrationsOnly()
        {
            return CreateMigrated("migrations-only", only: null).Root;
        }

        /// <summary>A root whose database the migrations <paramref name="only"/> lets through have run on, every one when it is null, and nothing after them.</summary>
        private static (TestRoot Root, DbUp.Engine.DatabaseUpgradeResult Result) CreateMigrated(string name, Func<string, bool>? only)
        {
            RootFolder root = RootFolder.Open(Path.Combine(RootsPath, name + "-" + Guid.NewGuid().ToString("N")));
            DbUp.Engine.DatabaseUpgradeResult result;
            using (DbConnection connection = root.Database.OpenConnection())
            {
                result = DatabaseMigrator.Upgrader(connection, only).PerformUpgrade();
            }

            Assert.True(result.Successful, result.Error?.ToString());
            return (new TestRoot(root), result);
        }

        public async ValueTask DisposeAsync()
        {
            // This root's pooled connections alone: another test may be using its own.
            Root.Database.Release();

            if (Directory.Exists(Root.Path))
            {
                Directory.Delete(Root.Path, recursive: true);
            }
        }

        private static string CreateTemplateDatabase()
        {
            // One template per run; earlier runs' templates are left over only because nothing deletes
            // a template while the run still copies it.
            if (Directory.Exists(RootsPath))
            {
                foreach (string previous in Directory.EnumerateDirectories(RootsPath, "template-*"))
                {
                    Directory.Delete(previous, recursive: true);
                }
            }

            RootFolder template = RootFolder.Open(Path.Combine(RootsPath, "template-" + Guid.NewGuid().ToString("N")));
            DatabaseMigrator.RunMigrations(template.Database, NullLogger.Instance);

            // Fold the write-ahead log into the file, so copying the file alone copies everything.
            using (DbConnection connection = template.Database.OpenConnection())
            {
                using DbCommand command = connection.CreateCommand();
                command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                command.ExecuteNonQuery();
            }

            template.Database.Release();
            return template.DatabasePath;
        }
    }
}
