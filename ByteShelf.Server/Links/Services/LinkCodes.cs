using System.Security.Cryptography;
using System.Text;

namespace ByteShelf.Server.Links.Services
{
    /// <summary>
    /// The codes that name links in their URLs, after each kind's route: <see cref="Length"/> base62 characters
    /// from a CSPRNG, about 71 bits. A link's row keeps only the code's SHA-256 (<see cref="HashOf"/>), so
    /// reading the database never hands out a working link; the code itself is answered once, to whoever made
    /// the link.
    /// </summary>
    public static class LinkCodes
    {
        /// <summary>How many characters a code has.</summary>
        public const int Length = 12;

        private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

        /// <summary>A new code, and the hash its link's row keeps.</summary>
        public static (string Code, byte[] Hash) Create()
        {
            string code = RandomNumberGenerator.GetString(Alphabet, Length);
            return (code, Hash(code));
        }

        /// <summary>The hash a link's row keeps of <paramref name="code"/>; null when it cannot be a code, which no row then has.</summary>
        public static byte[]? HashOf(string code)
        {
            return code.Length == Length && code.All(char.IsAsciiLetterOrDigit) ? Hash(code) : null;
        }

        private static byte[] Hash(string code)
        {
            return SHA256.HashData(Encoding.ASCII.GetBytes(code));
        }
    }
}
