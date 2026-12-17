namespace ByteShelf.Server.Connections
{
    /// <summary>
    /// Whether MCP clients can connect through OAuth on this server: only where its public address can be an
    /// OAuth issuer, https or http on a loopback host. A server on plain http elsewhere runs without it, as
    /// it runs without passkeys, and keys still work.
    /// </summary>
    /// <param name="OffReason">Why connecting is off, as the authorization server gave it; null while it is on.</param>
    public sealed record ConnectionsAvailability(string? OffReason)
    {
        public bool IsOn => OffReason == null;
    }
}
