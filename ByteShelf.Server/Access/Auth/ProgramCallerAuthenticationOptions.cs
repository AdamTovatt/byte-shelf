using Microsoft.AspNetCore.Authentication;

namespace ByteShelf.Server.Access.Auth
{
    /// <summary>The program scheme's options (<see cref="ProgramCallerAuthenticationHandler"/>).</summary>
    public sealed class ProgramCallerAuthenticationOptions : AuthenticationSchemeOptions
    {
        /// <summary>
        /// Whether a connection's access token is accepted: set by the Connections feature when its
        /// authorization server runs here. Off, only keys are; a connection's token is then nobody's.
        /// </summary>
        public bool AcceptsConnections { get; set; }
    }
}
