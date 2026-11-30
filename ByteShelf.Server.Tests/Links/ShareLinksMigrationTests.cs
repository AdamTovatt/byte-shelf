using System.Data.Common;
using ByteShelf.Server.Shared.Database;
using ByteShelf.Server.Tests.TestUtilities;
using EasyReasy.Database.Mapping;
using Microsoft.Extensions.Logging.Abstractions;

namespace ByteShelf.Server.Tests.Links
{
    /// <summary>
    /// Migration v0018 on a database made before it: the links, download and upload alike, whose signed tokens
    /// the server no longer reads, are dropped, and a row is kept only with its code's hash.
    /// </summary>
    public sealed class ShareLinksMigrationTests : IAsyncLifetime
    {
        private static readonly Guid Docs = Guid.Parse("10000000-0000-0000-0000-000000000001");
        private static readonly Guid Key = Guid.Parse("20000000-0000-0000-0000-000000000001");
        private static readonly Guid DownloadLink = Guid.Parse("30000000-0000-0000-0000-000000000001");
        private static readonly Guid UploadLink = Guid.Parse("30000000-0000-0000-0000-000000000002");

        private TestRoot _old = null!;

        public async Task InitializeAsync()
        {
            _old = TestRoot.CreateBefore("v0018");
            string now = StoredInstant.ToText(TestInstants.Now);
            await using (DbConnection connection = await _old.Root.Database.OpenConnectionAsync())
            {
                // Only the link rows are of interest: the download link's file need not be there.
                await connection.ExecuteAsync("PRAGMA foreign_keys = OFF");
                await connection.ExecuteAsync($"INSERT INTO shelf (id, name, quota_bytes, created_at, updated_at) VALUES ('{Docs:D}', 'docs', NULL, '{now}', '{now}')");
                await connection.ExecuteAsync($"INSERT INTO shelf_key (id, name, secret_sha256, created_at) VALUES ('{Key:D}', 'job', '{new string('a', 64)}', '{now}')");
                await connection.ExecuteAsync(
                    $"INSERT INTO shelf_link (id, shelf_id, kind, file_id, created_by_key_id, created_at, expires_at) VALUES ('{DownloadLink:D}', '{Docs:D}', 'download', '{Guid.NewGuid():D}', '{Key:D}', '{now}', '{now}')");
                await connection.ExecuteAsync(
                    $"INSERT INTO shelf_link (id, shelf_id, kind, path, overwrite, description, created_by_key_id, created_at, expires_at) VALUES ('{UploadLink:D}', '{Docs:D}', 'upload', '/in/a.txt', 1, 'the report', '{Key:D}', '{now}', '{now}')");
            }

            DatabaseMigrator.RunMigrations(_old.Root.Database, NullLogger.Instance);
        }

        public async Task DisposeAsync()
        {
            await _old.DisposeAsync();
        }

        [Fact]
        public async Task Migrate_DropsEveryLinkMadeBefore()
        {
            await using DbConnection connection = await _old.Root.Database.OpenConnectionAsync();

            Assert.Equal(0, await connection.QuerySingleAsync<long>("SELECT count(*) FROM shelf_link"));
        }

        [Fact]
        public async Task Migrate_UploadLinkWithoutACodesHash_IsRefused()
        {
            await using DbConnection connection = await _old.Root.Database.OpenConnectionAsync();
            string now = StoredInstant.ToText(TestInstants.Now);

            DbException refused = await Assert.ThrowsAnyAsync<DbException>(() => connection.ExecuteAsync(
                $"INSERT INTO shelf_link (id, shelf_id, kind, path, overwrite, created_by_key_id, created_at, expires_at) VALUES ('{UploadLink:D}', '{Docs:D}', 'upload', '/in/a.txt', 1, '{Key:D}', '{now}', '{now}')"));

            Assert.Contains("NOT NULL constraint failed: shelf_link.code_hash", refused.Message, StringComparison.Ordinal);
        }
    }
}
