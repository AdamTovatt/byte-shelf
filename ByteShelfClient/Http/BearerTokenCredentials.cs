using System.Net.Http.Headers;

namespace ByteShelfClient.Http
{
    /// <summary>
    /// A bearer token sent as it is on every request, never renewed: a shelf key, or an access token that
    /// whoever holds it renews (such as an OAuth connection's, which its MCP client refreshes).
    /// </summary>
    public sealed class BearerTokenCredentials : ByteShelfCredentials
    {
        private readonly string _token;

        /// <param name="token">The token, sent as <c>Authorization: Bearer</c>.</param>
        public BearerTokenCredentials(string token)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(token);
            _token = token;
        }

        internal override Task ApplyAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            return Task.CompletedTask;
        }
    }
}
