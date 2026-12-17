namespace ByteShelf.Server.Access.Auth
{
    /// <summary>The names that tie programs (keys and connections) into ASP.NET Core authentication.</summary>
    public static class ProgramCallerAuthentication
    {
        /// <summary>
        /// The scheme that authenticates a program: a shelf key, or a connection's access token
        /// (<see cref="ProgramCallerAuthenticationHandler"/>).
        /// </summary>
        public const string Scheme = "ProgramCaller";

        /// <summary>
        /// A signed-in user or a program. Only the endpoints that require this policy, or name the scheme
        /// themselves, run the program scheme, so neither a key nor a connection can reach the user endpoints.
        /// </summary>
        public const string ShelfCallerPolicy = "ShelfCaller";

        /// <summary>The claim a connection's tokens carry its id in.</summary>
        public const string ConnectionIdClaim = "connection_id";
    }
}
