using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Users.Models;
using ByteShelf.Server.Users.Repositories;
using ByteShelf.Server.Users.Services;

namespace ByteShelf.Server.Access.Services
{
    /// <summary>Finds a caller again by its <see cref="ShelfCallerReference"/>, for what acts later on its behalf.</summary>
    public sealed class ShelfCallers
    {
        private readonly IShelfKeyRepository _keyRepository;
        private readonly IUserRepository _userRepository;
        private readonly IConnectionRepository _connectionRepository;
        private readonly IUserLoginRepository _loginRepository;

        public ShelfCallers(IShelfKeyRepository keyRepository, IUserRepository userRepository, IConnectionRepository connectionRepository, IUserLoginRepository loginRepository)
        {
            _keyRepository = keyRepository;
            _userRepository = userRepository;
            _connectionRepository = connectionRepository;
            _loginRepository = loginRepository;
        }

        /// <summary>
        /// The caller as it is now, with a user's current roles; null once the key or user is deleted, or
        /// the connection ended, its user deleted or their password changed since it was approved.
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

        /// <summary>
        /// The connection as a caller, with its user as they are now; null once its user is deleted or their
        /// password is no longer the one it was approved with, which ends it as it ends the sessions that predate it.
        /// </summary>
        private async Task<ConnectionCaller?> ForConnectionAsync(Connection connection)
        {
            UserCredentials? credentials = await _loginRepository.GetCredentialsByUserIdAsync(connection.UserId);
            return credentials == null || !CredentialStamp.Matches(connection.CredentialStamp, credentials.PasswordHash)
                ? null
                : ShelfCaller.ForConnection(connection, credentials.User);
        }
    }
}
