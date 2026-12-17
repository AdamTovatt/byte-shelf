using ByteShelf.Server.Access.Models;
using ByteShelfCommon;

namespace ByteShelf.Server.Access.Repositories
{
    /// <summary>
    /// A caller as a row that refers to it holds it: a column for each kind the table can name, each a foreign key that
    /// cascades, of which exactly one is set (the table's own check says so). The one place a
    /// <see cref="ShelfCallerReference"/> or a <see cref="ReactorReference"/> becomes columns and back, for every table that names who made or gave something,
    /// and the SQL that asks about them.
    /// </summary>
    /// <param name="UserId">The user's id, in a column such as <c>user_id</c>; null for another kind.</param>
    /// <param name="KeyId">The key's id, in a column such as <c>shelf_key_id</c>; null for another kind.</param>
    /// <param name="ConnectionId">The connection's id, in a column such as <c>created_by_connection_id</c>; null for another kind.</param>
    public sealed record CallerColumns(Guid? UserId, Guid? KeyId, Guid? ConnectionId)
    {
        public static CallerColumns Of(ShelfCallerReference caller)
        {
            return caller.Kind switch
            {
                ShelfCallerKind.User => new CallerColumns(caller.Id, null, null),
                ShelfCallerKind.Key => new CallerColumns(null, caller.Id, null),
                ShelfCallerKind.Connection => new CallerColumns(null, null, caller.Id),
                _ => throw new InvalidOperationException($"No columns hold a {caller.Kind} caller."),
            };
        }

        /// <summary>A reactor as a table of reactions holds it, which has no connection column.</summary>
        public static CallerColumns Of(ReactorReference reactor)
        {
            return Of(reactor.ToCaller());
        }

        /// <summary>
        /// Whether a row's caller, in <paramref name="userColumn"/> and <paramref name="keyColumn"/> of a table that names
        /// only users and keys, is the one in the parameters <paramref name="userParameter"/> and
        /// <paramref name="keyParameter"/>, as <see cref="Of(ReactorReference)"/> fills them.
        /// </summary>
        public static string MatchSql(string userColumn, string keyColumn, string userParameter, string keyParameter)
        {
            return $"{userColumn} IS @{userParameter} AND {keyColumn} IS @{keyParameter}";
        }

        /// <summary>
        /// The caller's name, its user's, its key's or its connection's, read through joins on the tables
        /// <c>{prefix}_user</c>, <c>{prefix}_key</c> and <c>{prefix}_connection</c>; no connection's without a
        /// <paramref name="connectionColumn"/>, for a table that names none.
        /// </summary>
        public static CallerNameSql NameSql(string prefix, string userColumn, string keyColumn, string? connectionColumn = null)
        {
            string joins = $@"
                LEFT JOIN user_account {prefix}_user ON {prefix}_user.id = {userColumn}
                LEFT JOIN shelf_key {prefix}_key ON {prefix}_key.id = {keyColumn}";
            if (connectionColumn == null)
            {
                return new CallerNameSql($"COALESCE({prefix}_user.display_name, {prefix}_key.name)", joins);
            }

            return new CallerNameSql(
                $"COALESCE({prefix}_user.display_name, {prefix}_key.name, {prefix}_connection.client_name)",
                $@"{joins}
                LEFT JOIN connection {prefix}_connection ON {prefix}_connection.id = {connectionColumn}");
        }

        /// <exception cref="InvalidOperationException">Neither a user nor a key is set, which a table of reactions' check rules out.</exception>
        public ReactorReference ToReactor()
        {
            return UserId is Guid userId ? new ReactorReference(ReactorKind.User, userId)
                : KeyId is Guid keyId ? new ReactorReference(ReactorKind.Key, keyId)
                : throw new InvalidOperationException("The row names no reactor.");
        }

        /// <exception cref="InvalidOperationException">None is set, which the table's check rules out.</exception>
        public ShelfCallerReference ToReference()
        {
            return UserId is Guid userId ? new ShelfCallerReference(ShelfCallerKind.User, userId)
                : KeyId is Guid keyId ? new ShelfCallerReference(ShelfCallerKind.Key, keyId)
                : ConnectionId is Guid connectionId ? new ShelfCallerReference(ShelfCallerKind.Connection, connectionId)
                : throw new InvalidOperationException("The row names no caller.");
        }
    }

    /// <summary>A caller's name as a query reads it: <paramref name="Select"/> through <paramref name="Joins"/>.</summary>
    public sealed record CallerNameSql(string Select, string Joins);
}
