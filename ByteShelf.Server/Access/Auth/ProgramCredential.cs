namespace ByteShelf.Server.Access.Auth
{
    /// <summary>How a program's request presented what it was authenticated with: a key in its header, or a bearer token (a key or a connection's).</summary>
    public enum ProgramCredentialKind
    {
        Key = 0,
        Bearer = 1,
    }

    /// <summary>
    /// The credential a program's request was authenticated with, as presented, for what calls the API on
    /// its behalf within the request (the MCP tools) to present the same.
    /// </summary>
    public sealed record ProgramCredential(ProgramCredentialKind Kind, string Value)
    {
        /// <summary>A key in <see cref="ByteShelfCommon.ShelfKeys.HeaderName"/>.</summary>
        public static ProgramCredential Key(string secret)
        {
            return new ProgramCredential(ProgramCredentialKind.Key, secret);
        }

        /// <summary>A bearer token: a key, or a connection's access token.</summary>
        public static ProgramCredential Bearer(string token)
        {
            return new ProgramCredential(ProgramCredentialKind.Bearer, token);
        }
    }
}
