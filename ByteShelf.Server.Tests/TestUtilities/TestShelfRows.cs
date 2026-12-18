using System.Data.Common;
using EasyReasy.Database.Mapping;

namespace ByteShelf.Server.Tests.TestUtilities
{
    /// <summary>Writes shelves, files and the sizes of derived files straight into a database, for tests of its schema and migrations.</summary>
    internal static class TestShelfRows
    {
        private const string Instant = "2026-01-01T00:00:00Z";

        /// <summary>A shelf and its root directory, which has the shelf's id.</summary>
        public static async Task InsertShelfAsync(DbConnection connection, Guid shelf)
        {
            await connection.ExecuteAsync(
                $"INSERT INTO shelf (id, name, created_at, updated_at) VALUES (@Shelf, @Name, '{Instant}', '{Instant}')",
                new { Shelf = shelf, Name = $"shelf-{shelf:N}" });
            await connection.ExecuteAsync(
                $"INSERT INTO directory (id, shelf_id, name, created_at, updated_at) VALUES (@Shelf, @Shelf, '', '{Instant}', '{Instant}')",
                new { Shelf = shelf });
        }

        /// <summary>A file in the shelf's root, live or in the trash.</summary>
        public static Task InsertFileAsync(DbConnection connection, Guid shelf, string name, long sizeBytes, string sha256, bool trashed = false)
        {
            return connection.ExecuteAsync(
                $@"INSERT INTO file (id, shelf_id, directory_id, name, content_type, size_bytes, sha256, created_at, updated_at, deleted_at, deletion_id)
                   VALUES (@Id, @Shelf, @Shelf, @Name, 'text/plain', @SizeBytes, @Sha256, '{Instant}', '{Instant}', @DeletedAt, @DeletionId)",
                new
                {
                    Id = Guid.NewGuid(),
                    Shelf = shelf,
                    Name = name,
                    SizeBytes = sizeBytes,
                    Sha256 = sha256,
                    DeletedAt = trashed ? Instant : null,
                    DeletionId = trashed ? Guid.NewGuid() : (Guid?)null,
                });
        }

        /// <summary>That a derived file of <paramref name="kind"/> made of the contents takes <paramref name="bytes"/>.</summary>
        public static Task InsertDerivedSizeAsync(DbConnection connection, string sha256, string kind, long bytes)
        {
            return connection.ExecuteAsync("INSERT INTO derived_size (sha256, kind, size_bytes) VALUES (@Sha256, @Kind, @Bytes)", new { Sha256 = sha256, Kind = kind, Bytes = bytes });
        }
    }
}
