using System.Security.Cryptography;
using System.Text;
using EasyReasy.Database;
using EasyReasy.Database.Mapping;

namespace ByteShelf.Server.Tests.TestUtilities
{
    /// <summary>What a link's row keeps of its code, of every kind alike: its SHA-256 alone.</summary>
    internal static class StoredLinkCodes
    {
        /// <summary>
        /// Checks that the one <c>shelf_link</c> row in the database keeps the SHA-256 of <paramref name="code"/>,
        /// and that no column of it gives the code back.
        /// </summary>
        public static async Task AssertOnlyTheHashOfAsync(IDbSessionFactory sessions, string code)
        {
            await using IDbSession session = await sessions.CreateSessionAsync();
            IEnumerable<string> columns = await session.Connection.QueryAsync<string>("SELECT name FROM pragma_table_info('shelf_link') ORDER BY cid");
            string row = await session.Connection.QuerySingleAsync<string>(
                "SELECT " + string.Join(" || '|' || ", columns.Select(column => $"COALESCE(CAST({column} AS TEXT), '')")) + " FROM shelf_link");
            string hash = await session.Connection.QuerySingleAsync<string>("SELECT hex(code_hash) FROM shelf_link");

            Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(code))), hash);
            Assert.DoesNotContain(code, row, StringComparison.Ordinal);

            // Nor the code's bytes, as a BLOB holding them shows them in hex.
            Assert.DoesNotContain(Convert.ToHexString(Encoding.ASCII.GetBytes(code)), row + hash, StringComparison.OrdinalIgnoreCase);
        }
    }
}
