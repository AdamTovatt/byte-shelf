using ByteShelf.Server.ChangeLog.Models;
using ByteShelf.Server.Storage.Repositories;
using ByteShelf.Server.Tests.TestUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.Storage
{
    /// <summary>
    /// Every type a file owns has a table that keeps it in step with the file. The server and a backup both have their
    /// tables from <see cref="FileOwnedTables.Create"/>, the only way to make them.
    /// </summary>
    public sealed class FileOwnedTablesTests : IAsyncLifetime
    {
        private ServerTestHost _host = null!;

        public async Task InitializeAsync()
        {
            _host = await ServerTestHost.StartAsync();
        }

        public async Task DisposeAsync()
        {
            await _host.DisposeAsync();
        }

        [Fact]
        public void EntityTypes_OfTheTables_AreEveryTypeAFileOwns()
        {
            using IServiceScope scope = _host.Services.CreateScope();
            IEnumerable<string> ownedByFiles = ChangeEntityType.Owned.Keys.Where(ChangeEntityType.IsOwnedByFile).Order(StringComparer.Ordinal);

            IEnumerable<string> kept = scope.ServiceProvider.GetRequiredService<FileOwnedTables>().EntityTypes;

            Assert.Equal(ownedByFiles, kept.Order(StringComparer.Ordinal));
        }
    }
}
