using ByteShelf.Server.Users.Models;
using ByteShelfCommon;

namespace ByteShelf.Server.Access.Models
{
    /// <summary>
    /// Who is calling a shelf endpoint: a signed-in user (perhaps an admin, <see cref="UserCaller"/>), a
    /// program with a key (<see cref="KeyCaller"/>), or a user's connection, an MCP client they approved
    /// (<see cref="ConnectionCaller"/>). Each kind is its own type carrying only its own data, and every
    /// rule about callers matches on the type, so a connection is never read as its user. A request
    /// carrying a key or a connection's token acts as that, even beside a user's token.
    /// </summary>
    public abstract class ShelfCaller
    {
        private protected ShelfCaller(ShelfCallerReference reference)
        {
            Reference = reference;
        }

        /// <summary>The caller, as stored with what it starts or gives (an upload, a link), to find again later with <c>ShelfCallers.FindAsync</c>.</summary>
        public ShelfCallerReference Reference { get; }

        public ShelfCallerKind Kind => Reference.Kind;

        /// <summary>
        /// Who a reaction the caller gives names, and whose reactions are the caller's own: the caller itself, but a
        /// connection's user, as a connection reacts as its user.
        /// </summary>
        public abstract ReactorReference Reactor { get; }

        /// <summary>Whether the caller is a user with the admin role; never a key or a connection, whatever its user is.</summary>
        public virtual bool IsAdmin => false;

        public static UserCaller ForUser(Guid userId, bool isAdmin)
        {
            return new UserCaller(userId, isAdmin);
        }

        /// <summary>A stored user, an admin when they hold the admin role.</summary>
        public static UserCaller ForUser(User user)
        {
            return ForUser(user.Id, user.Roles.Contains(UserRoles.Admin));
        }

        public static KeyCaller ForKey(ShelfKey key)
        {
            return new KeyCaller(key);
        }

        /// <summary>A connection acting as <paramref name="user"/>, its user as they are now.</summary>
        /// <exception cref="ArgumentException"><paramref name="user"/> is not the connection's user.</exception>
        public static ConnectionCaller ForConnection(Connection connection, User user)
        {
            if (connection.UserId != user.Id)
            {
                throw new ArgumentException($"The connection {connection.Id:D} acts as another user.", nameof(user));
            }

            return new ConnectionCaller(connection, ForUser(user));
        }
    }

    /// <summary>A signed-in user, perhaps an admin.</summary>
    public sealed class UserCaller : ShelfCaller
    {
        private readonly bool _isAdmin;

        internal UserCaller(Guid userId, bool isAdmin)
            : base(new ShelfCallerReference(ShelfCallerKind.User, userId))
        {
            _isAdmin = isAdmin;
        }

        public override bool IsAdmin => _isAdmin;

        public override ReactorReference Reactor => new ReactorReference(ReactorKind.User, Reference.Id);
    }

    /// <summary>A program holding a shelf key.</summary>
    public sealed class KeyCaller : ShelfCaller
    {
        internal KeyCaller(ShelfKey key)
            : base(new ShelfCallerReference(ShelfCallerKind.Key, key.Id))
        {
            Key = key;
        }

        /// <summary>The key the request presented.</summary>
        public ShelfKey Key { get; }

        public override ReactorReference Reactor => new ReactorReference(ReactorKind.Key, Key.Id);
    }

    /// <summary>A user's connection: an MCP client they approved through OAuth, acting as them.</summary>
    public sealed class ConnectionCaller : ShelfCaller
    {
        internal ConnectionCaller(Connection connection, UserCaller user)
            : base(new ShelfCallerReference(ShelfCallerKind.Connection, connection.Id))
        {
            Connection = connection;
            User = user;
        }

        /// <summary>The connection the request's token was issued to.</summary>
        public Connection Connection { get; }

        /// <summary>The user it acts as, as a caller of their own: what the connection may do is never more than they may.</summary>
        public UserCaller User { get; }

        public override ReactorReference Reactor => User.Reactor;
    }
}
