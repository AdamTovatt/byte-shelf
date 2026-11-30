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

        [Theory]
        [InlineData("a folder's that opens as the file", "'file'", false, true)]
        [InlineData("a folder's that opens as a page", "'page'", false, true)]
        [InlineData("a file's that says not how it opens", "NULL", true, false)]
        [InlineData("one that names a file and a folder", "'page'", true, true)]
        [InlineData("one that names neither", "'page'", false, false)]
        public async Task Migrate_ShareLinkOfTheWrongShape_IsRefused(string shape, string opens, bool file, bool folder)
        {
            await using DbConnection connection = await _old.Root.Database.OpenConnectionAsync();
            await connection.ExecuteAsync("PRAGMA foreign_keys = OFF");
            string now = StoredInstant.ToText(TestInstants.Now);
            string fileId = file ? $"'{Guid.NewGuid():D}'" : "NULL";
            string folderId = folder ? $"'{Guid.NewGuid():D}'" : "NULL";

            DbException refused = await Assert.ThrowsAnyAsync<DbException>(() => connection.ExecuteAsync(
                $"INSERT INTO shelf_link (id, shelf_id, kind, code_hash, opens, file_id, directory_id, created_by_key_id, created_at, expires_at) "
                + $"VALUES ('{Guid.NewGuid():D}', '{Docs:D}', 'share', randomblob(32), {opens}, {fileId}, {folderId}, '{Key:D}', '{now}', '{now}')"));

            Assert.True(refused.Message.Contains("CHECK constraint failed: shelf_link_kind_target", StringComparison.Ordinal), $"{shape}: {refused.Message}");
        }

        [Fact]
        public async Task Migrate_UploadLinkThatSaysNotWhetherItOverwrites_IsRefused()
        {
            await using DbConnection connection = await _old.Root.Database.OpenConnectionAsync();
            string now = StoredInstant.ToText(TestInstants.Now);

            DbException refused = await Assert.ThrowsAnyAsync<DbException>(() => connection.ExecuteAsync(
                $"INSERT INTO shelf_link (id, shelf_id, kind, code_hash, path, created_by_key_id, created_at, expires_at) VALUES ('{UploadLink:D}', '{Docs:D}', 'upload', randomblob(32), '/in/a.txt', '{Key:D}', '{now}', '{now}')"));

            Assert.Contains("CHECK constraint failed: shelf_link_kind_target", refused.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("'page'", true, false)]
        [InlineData("'file'", true, false)]
        [InlineData("NULL", false, true)]
        public async Task Migrate_ShareLinkOfItsShape_IsTaken(string opens, bool file, bool folder)
        {
            await using DbConnection connection = await _old.Root.Database.OpenConnectionAsync();
            await connection.ExecuteAsync("PRAGMA foreign_keys = OFF");
            string now = StoredInstant.ToText(TestInstants.Now);
            string fileId = file ? $"'{Guid.NewGuid():D}'" : "NULL";
            string folderId = folder ? $"'{Guid.NewGuid():D}'" : "NULL";

            await connection.ExecuteAsync(
                $"INSERT INTO shelf_link (id, shelf_id, kind, code_hash, opens, file_id, directory_id, created_by_key_id, created_at, expires_at) "
                + $"VALUES ('{Guid.NewGuid():D}', '{Docs:D}', 'share', randomblob(32), {opens}, {fileId}, {folderId}, '{Key:D}', '{now}', '{now}')");

            Assert.Equal(1, await connection.QuerySingleAsync<long>("SELECT count(*) FROM shelf_link"));
        }
    }
}
