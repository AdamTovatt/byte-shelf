using System.Security.Cryptography;
using System.Text;

namespace ByteShelf.Server.ChangeLog.Models
{
    /// <summary>
    /// The id of a row there is at most one of for what it is about, such as a plugin's document about a file or a
    /// reaction: the change log names an entity by a Guid, and one made from what the row is about means a primary and
    /// its replicas never hold two rows about the same.
    /// </summary>
    internal static class StableEntityId
    {
        /// <param name="scope">
        /// Whose rows: a plugin's id, for what a plugin keeps, or a scope of the server's own here, which holds an
        /// underscore no plugin id may (<c>[a-z0-9-]+</c>). Neither holds a colon.
        /// </param>
        /// <param name="about">What the row is about, as text.</param>
        public static Guid For(string scope, string about)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{scope}:{about}"));
            return new Guid(hash.AsSpan(0, 16));
        }
    }
}
