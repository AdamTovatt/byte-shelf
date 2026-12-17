using System.Data.Common;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Tests.TestUtilities;
using EasyReasy.Database.Mapping;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.Access
{
    /// <summary>Every logged table that refers to a user or a key has a table in <see cref="CallerOwnedTables"/>, so deleting the caller logs its rows going.</summary>
    public sealed class CallerOwnedTablesTests : IAsyncLifetime
    {
        /// <summary>
        /// Tables of this server's own that no change log holds, so the database removes their rows with their caller by
        /// the foreign key: a replica never hears of them and has no need to. A user's connections are each server's own
        /// too, and go with the user by the cascade, taking their shelves, codes, tokens and links with them.
        /// </summary>
        private static readonly IReadOnlyList<string> Unlogged = ["connection", "password_reset_token", "shelf_link"];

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
        public async Task Tables_AreEveryLoggedTableThatRefersToAUserOrAKey()
        {
            using IServiceScope scope = _host.Services.CreateScope();
            await using DbConnection connection = await scope.ServiceProvider.GetRequiredService<DbDataSource>().OpenConnectionAsync();
            IEnumerable<string> referring = await connection.QueryAsync<string>(@"
                SELECT DISTINCT m.name
                FROM sqlite_master m, pragma_foreign_key_list(m.name) f
                WHERE m.type = 'table' AND f.""table"" IN ('user_account', 'shelf_key')");

            IEnumerable<string> registered = scope.ServiceProvider.GetServices<ICallerOwnedRows>().Select(rows => rows.Table);

            Assert.Equal(
                referring.Except(Unlogged).Order(StringComparer.Ordinal),
                registered.Order(StringComparer.Ordinal));
        }
    }
}
