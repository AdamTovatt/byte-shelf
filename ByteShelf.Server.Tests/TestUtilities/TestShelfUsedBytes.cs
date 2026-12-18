using ByteShelf.Server.ChangeLog.Repositories;
using ByteShelf.Server.Shared.Database;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Storage.Repositories;
using EasyReasy.Database;
using EasyReasy.Database.Mapping;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.TestUtilities
{
    /// <summary>Holds the used bytes a server's shelves keep to the recount of their file rows, the oracle the triggers answer to.</summary>
    internal static class TestShelfUsedBytes
    {
        /// <summary>
        /// That every shelf keeps the used bytes a count of its file rows gives, and that each shelf in
        /// <paramref name="expected"/> keeps the bytes given there, so the two do not agree on a mistake.
        /// </summary>
        /// <param name="services">The server's services, or a scope of them.</param>
        public static async Task AssertUsedBytesAsync(IServiceProvider services, params (Guid ShelfId, long Bytes)[] expected)
        {
            using IServiceScope scope = services.CreateScope();
            await AssertUsedBytesAsync(scope.ServiceProvider.GetRequiredService<IShelfRepository>(), expected);
        }

        /// <inheritdoc cref="AssertUsedBytesAsync(IServiceProvider, (Guid ShelfId, long Bytes)[])"/>
        public static Task AssertUsedBytesAsync(IServiceProvider services, params (Shelf Shelf, long Bytes)[] expected)
        {
            return AssertUsedBytesAsync(services, expected.Select(shelf => (shelf.Shelf.Id, shelf.Bytes)).ToArray());
        }

        /// <inheritdoc cref="AssertUsedBytesAsync(IServiceProvider, (Guid ShelfId, long Bytes)[])"/>
        /// <param name="database">A database no server runs on, read as the server reads it.</param>
        public static Task AssertUsedBytesAsync(DatabaseFile database, params (Guid ShelfId, long Bytes)[] expected)
        {
            DbSessionFactory sessions = new DbSessionFactory(database);
            return AssertUsedBytesAsync(new ShelfRepository(database, sessions, new ChangeLogRepository(database, sessions)), expected);
        }

        /// <summary>Sets what the shelf keeps as used, as no write path can, for a total gone wrong.</summary>
        public static Task SetUsedBytesAsync(IServiceProvider services, Shelf shelf, long usedBytes)
        {
            return services.InTransactionAsync((_, session) => session.Connection.ExecuteAsync(
                "UPDATE shelf SET used_bytes = @UsedBytes WHERE id = @Id", new { shelf.Id, UsedBytes = usedBytes }, transaction: session.Transaction));
        }

        /// <inheritdoc cref="AssertUsedBytesAsync(IServiceProvider, (Guid ShelfId, long Bytes)[])"/>
        public static async Task AssertUsedBytesAsync(IShelfRepository shelves, params (Guid ShelfId, long Bytes)[] expected)
        {
            IReadOnlyList<UsedBytesRecount> recounts = await shelves.RecountUsedBytesAsync();

            Assert.Equal(recounts.Select(recount => (recount.ShelfId, recount.RecountedBytes)), recounts.Select(recount => (recount.ShelfId, recount.KeptBytes)));
            Assert.Equal(
                expected.OrderBy(shelf => shelf.ShelfId),
                recounts.Where(recount => expected.Any(shelf => shelf.ShelfId == recount.ShelfId)).Select(recount => (recount.ShelfId, recount.KeptBytes)).OrderBy(shelf => shelf.ShelfId));
        }
    }
}
