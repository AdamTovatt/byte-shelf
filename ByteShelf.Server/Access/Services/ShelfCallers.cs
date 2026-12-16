using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Users.Models;
using ByteShelf.Server.Users.Repositories;

namespace ByteShelf.Server.Access.Services
{
    /// <summary>Finds a caller again by its <see cref="ShelfCallerReference"/>, for what acts later on its behalf.</summary>
    public sealed class ShelfCallers
    {
        private readonly IShelfKeyRepository _keyRepository;
        private readonly IUserRepository _userRepository;
        private readonly IConnectionRepository _connectionRepository;

        public ShelfCallers(IShelfKeyRepository keyRepository, IUserRepository userRepository, IConnectionRepository connectionRepository)
        {
            _keyRepository = keyRepository;
            _userRepository = userRepository;
            _connectionRepository = connectionRepository;
        }

        /// <summary>
        /// The caller as it is now, with a user's current roles; null once the key or user is deleted, or
        /// the connection ended or its user deleted.
        /// </summary>
        public async Task<ShelfCaller?> FindAsync(ShelfCallerReference reference)
        {
            switch (reference.Kind)
            {
                case ShelfCallerKind.Key:
                    ShelfKey? key = await _keyRepository.GetByIdAsync(reference.Id);
                    return key == null ? null : ShelfCaller.ForKey(key);
                case ShelfCallerKind.User:
                    User? user = await _userRepository.GetByIdAsync(reference.Id);
                    return user == null ? null : ShelfCaller.ForUser(user);
                case ShelfCallerKind.Connection:
                    Connection? connection = await _connectionRepository.GetAsync(reference.Id);
                    return connection == null ? null : await ForConnectionAsync(connection);
                default:
                    throw new InvalidOperationException($"No caller is found for a {reference.Kind} reference.");
            }
        }

        /// <summary>
        /// The connection a token was issued for, as a caller, when the token still speaks for it: the
        /// connection id it carries names a connection that works, issued to the same user
        /// (<paramref name="subject"/>) and client. Null otherwise. Every request with a connection's access
        /// token and every refresh asks this, so ending a connection or deleting its user stops both at once.
        /// </summary>
        public async Task<ConnectionCaller?> ForConnectionTokenAsync(string? connectionId, string? subject, string? clientId)
        {
            if (!Guid.TryParse(connectionId, out Guid id) || await _connectionRepository.GetAsync(id) is not Connection connection)
            {
                return null;
            }

            return subject == connection.UserId.ToString() && clientId == connection.ClientId ? await ForConnectionAsync(connection) : null;
        }

        /// <summary>The connection as a caller, with its user as they are now; null once it ended or its user is deleted.</summary>
        private async Task<ConnectionCaller?> ForConnectionAsync(Connection connection)
        {
            if (connection.EndedAt != null)
            {
                return null;
            }

            User? user = await _userRepository.GetByIdAsync(connection.UserId);
            return user == null ? null : ShelfCaller.ForConnection(connection, user);
        }
    }
}
