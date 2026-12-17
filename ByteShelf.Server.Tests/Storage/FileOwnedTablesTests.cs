using System.Data.Common;
using ByteShelf.Server.Backup.Services;
using ByteShelf.Server.ChangeLog.Models;
using ByteShelf.Server.ChangeLog.Repositories;
using ByteShelf.Server.Metadata.Repositories;
using ByteShelf.Server.Storage.Repositories;
using ByteShelf.Server.Tests.TestUtilities;
using EasyReasy.Database;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.Storage
{
    /// <summary>Every type a file owns has a table that keeps it in step with the file, in the server and in a backup alike.</summary>
    public sealed class FileOwnedTablesTests : IAsyncLifetime
    {
        private static readonly IEnumerable<string> OwnedByFiles = ChangeEntityType.Owned
            .Where(owned => owned.Value.EntityType == ChangeEntityType.File)
            .Select(owned => owned.Key)
            .Order(StringComparer.Ordinal);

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
        public void EntityTypes_OfTheServersTables_AreEveryTypeAFileOwns()
        {
            using IServiceScope scope = _host.Services.CreateScope();

            IEnumerable<string> kept = scope.ServiceProvider.GetRequiredService<FileOwnedTables>().EntityTypes;

            Assert.Equal(OwnedByFiles, kept.Order(StringComparer.Ordinal));
        }

        [Fact]
        public void EntityTypes_OfABackupsTables_AreEveryTypeAFileOwns()
        {
            using IServiceScope scope = _host.Services.CreateScope();
            IServiceProvider services = scope.ServiceProvider;

            FileOwnedTables backups = RootBackup.OwnedTablesOf(
                services.GetRequiredService<DbDataSource>(),
                services.GetRequiredService<IDbSessionFactory>(),
                services.GetRequiredService<IChangeLogRepository>(),
                services.GetRequiredService<IPluginFieldValueRepository>());

            Assert.Equal(OwnedByFiles, backups.EntityTypes.Order(StringComparer.Ordinal));
        }
    }
}
