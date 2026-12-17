using System.Data.Common;
using ByteShelf.Server.Shared.Database;
using ByteShelf.Server.Tests.TestUtilities;
using EasyReasy.Database.Mapping;
using Microsoft.Extensions.Logging.Abstractions;

namespace ByteShelf.Server.Tests.Connections
{
    /// <summary>
    /// Migration v0019 on a database made before it: the links table is rebuilt with a connection as a third
    /// kind of maker. Every link made before is kept as it was, and each link still has exactly one maker.
    /// </summary>
    public sealed class ConnectionsMigrationTests : IAsyncLifetime
    {
        private static readonly Guid Docs = Guid.Parse("10000000-0000-0000-0000-000000000001");
        private static readonly Guid Key = Guid.Parse("20000000-0000-0000-0000-000000000001");
        private static readonly Guid User = Guid.Parse("40000000-0000-0000-0000-000000000001");
        private static readonly Guid Connection = Guid.Parse("50000000-0000-0000-0000-000000000001");
        private static readonly Guid FolderLink = Guid.Parse("30000000-0000-0000-0000-000000000001");
        private static readonly Guid UploadLink = Guid.Parse("30000000-0000-0000-0000-000000000002");
        private static readonly string Now = StoredInstant.ToText(TestInstants.Now);

        private TestRoot _old = null!;
        private Guid _folder;

        public async Task InitializeAsync()
        {
            _old = TestRoot.CreateBefore("v0019");
            _folder = Guid.NewGuid();
            await using (DbConnection connection = await _old.Root.Database.OpenConnectionAsync())
            {
                // The rebuild copies the links with foreign keys checked, so what they name is there.
                await connection.ExecuteAsync($"INSERT INTO shelf (id, name, quota_bytes, created_at, updated_at) VALUES ('{Docs:D}', 'docs', NULL, '{Now}', '{Now}')");
                await connection.ExecuteAsync($"INSERT INTO directory (id, shelf_id, parent_id, name, created_at, updated_at) VALUES ('{_folder:D}', '{Docs:D}', NULL, '', '{Now}', '{Now}')");
                await connection.ExecuteAsync($"INSERT INTO shelf_key (id, name, secret_sha256, created_at) VALUES ('{Key:D}', 'job', '{new string('a', 64)}', '{Now}')");
                await connection.ExecuteAsync($"INSERT INTO user_account (id, email, display_name, created_at, updated_at) VALUES ('{User:D}', 'ada@example.test', 'Ada', '{Now}', '{Now}')");
                await connection.ExecuteAsync(
                    $"INSERT INTO shelf_link (id, shelf_id, kind, code_hash, directory_id, created_by_user_id, created_at, expires_at) "
                    + $"VALUES ('{FolderLink:D}', '{Docs:D}', 'share', zeroblob(32), '{_folder:D}', '{User:D}', '{Now}', '{Now}')");
                await connection.ExecuteAsync(
                    $"INSERT INTO shelf_link (id, shelf_id, kind, code_hash, path, overwrite, description, created_by_key_id, created_at, expires_at) "
                    + $"VALUES ('{UploadLink:D}', '{Docs:D}', 'upload', randomblob(32), '/in/a.txt', 1, 'the report', '{Key:D}', '{Now}', '{Now}')");
            }

            DatabaseMigrator.RunMigrations(_old.Root.Database, NullLogger.Instance);
        }

        public async Task DisposeAsync()
        {
            await _old.DisposeAsync();
        }

        [Fact]
        public async Task Migrate_LinksMadeBefore_AreKeptAsTheyWere()
        {
            await using DbConnection connection = await _old.Root.Database.OpenConnectionAsync();

            List<(string Id, string Kind, string? Directory, string? Path, string? User, string? Key, string? Connection)> links = (await connection.QueryAsync<LinkRow>(
                "SELECT id, kind, directory_id AS DirectoryId, path, created_by_user_id AS UserId, created_by_key_id AS KeyId, created_by_connection_id AS ConnectionId FROM shelf_link ORDER BY id"))
                .Select(row => (row.Id, row.Kind, row.DirectoryId, row.Path, row.UserId, row.KeyId, row.ConnectionId))
                .ToList();

            Assert.Equal(
                new (string, string, string?, string?, string?, string?, string?)[]
                {
                    (FolderLink.ToString("D"), "share", _folder.ToString("D"), null, User.ToString("D"), null, null),
                    (UploadLink.ToString("D"), "upload", null, "/in/a.txt", null, Key.ToString("D"), null),
                },
                links);
        }

        [Fact]
        public async Task Migrate_LinkMadeByAConnection_IsTakenAndGoesWithIt()
        {
            await using DbConnection connection = await _old.Root.Database.OpenConnectionAsync();
            await InsertConnectionAsync(connection);

            await connection.ExecuteAsync(UploadLinkBy($"NULL, NULL, '{Connection:D}'"));
            long made = await connection.QuerySingleAsync<long>($"SELECT count(*) FROM shelf_link WHERE created_by_connection_id = '{Connection:D}'");
            await connection.ExecuteAsync($"DELETE FROM connection WHERE id = '{Connection:D}'");
            long left = await connection.QuerySingleAsync<long>($"SELECT count(*) FROM shelf_link WHERE created_by_connection_id = '{Connection:D}'");

            Assert.Equal((1L, 0L), (made, left));
        }

        [Theory]
        [InlineData("a user and a connection", true, false, true)]
        [InlineData("a key and a connection", false, true, true)]
        [InlineData("nobody", false, false, false)]
        public async Task Migrate_LinkWithoutExactlyOneMaker_IsRefused(string makers, bool user, bool key, bool byConnection)
        {
            await using DbConnection connection = await _old.Root.Database.OpenConnectionAsync();
            await InsertConnectionAsync(connection);
            string columns = $"{(user ? $"'{User:D}'" : "NULL")}, {(key ? $"'{Key:D}'" : "NULL")}, {(byConnection ? $"'{Connection:D}'" : "NULL")}";

            DbException refused = await Assert.ThrowsAnyAsync<DbException>(() => connection.ExecuteAsync(UploadLinkBy(columns)));

            Assert.True(refused.Message.Contains("CHECK constraint failed: shelf_link_one_maker", StringComparison.Ordinal), $"{makers}: {refused.Message}");
        }

        private static async Task InsertConnectionAsync(DbConnection connection)
        {
            await connection.ExecuteAsync(
                "INSERT INTO connection (id, user_id, request_hash, client_id, client_name, approved_at, credential_stamp) "
                + $"VALUES ('{Connection:D}', '{User:D}', '{new string('b', 64)}', 'https://agent.example/client.json', 'Agent', '{Now}', '{new string('c', 64)}')");
        }

        private static string UploadLinkBy(string makerColumns)
        {
            return "INSERT INTO shelf_link (id, shelf_id, kind, code_hash, path, overwrite, created_by_user_id, created_by_key_id, created_by_connection_id, created_at, expires_at) "
                + $"VALUES ('{Guid.NewGuid():D}', '{Docs:D}', 'upload', randomblob(32), '/in/b.txt', 0, {makerColumns}, '{Now}', '{Now}')";
        }

        private sealed class LinkRow
        {
            public string Id { get; set; } = string.Empty;
            public string Kind { get; set; } = string.Empty;
            public string? DirectoryId { get; set; }
            public string? Path { get; set; }
            public string? UserId { get; set; }
            public string? KeyId { get; set; }
            public string? ConnectionId { get; set; }
        }
    }
}
