using System.Net;
using System.Net.Http.Json;
using ByteShelf.Server.Access.Auth;
using ByteShelf.Server.Connections.Models;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfCommon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ByteShelf.Server.Tests.Connections
{
    /// <summary>
    /// A server whose public address cannot be an OAuth issuer, plain http to another machine: it starts
    /// without the authorization server, as it starts without passkeys, and keys still work.
    /// </summary>
    public sealed class ConnectionsOffTests : IAsyncLifetime
    {
        private ServerTestHost _host = null!;

        public async Task InitializeAsync()
        {
            _host = await ServerTestHost.StartAsync(appBaseUrl: "http://shelf.example.test/");
            await _host.CreateShelfAsync("docs");
        }

        public async Task DisposeAsync()
        {
            await _host.DisposeAsync();
        }

        [Fact]
        public async Task Start_PlainHttpElsewhere_ServesNoAuthorizationServer()
        {
            HttpStatusCode metadata = (await _host.AnonymousClient.GetAsync("/.well-known/oauth-authorization-server")).StatusCode;
            HttpStatusCode register = (await _host.AnonymousClient.PostAsJsonAsync("/oauth/register", new { redirect_uris = new[] { "https://claude.ai/api/mcp/auth_callback" } })).StatusCode;

            Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (metadata, register));
        }

        [Fact]
        public void Start_PlainHttpElsewhere_AcceptsNoConnection()
        {
            ProgramCallerAuthenticationOptions options = _host.Services.GetRequiredService<IOptionsMonitor<ProgramCallerAuthenticationOptions>>().Get(ProgramCallerAuthentication.Scheme);

            Assert.False(options.AcceptsConnections);
        }

        [Fact]
        public async Task Start_PlainHttpElsewhere_KeysAndConnectedAppsStillWork()
        {
            using HttpClient key = await _host.CreateKeyClientAsync("docs", ShelfPermission.Read);

            HttpStatusCode withKey = (await key.GetAsync("/api/shelves/docs")).StatusCode;
            List<ConnectedApp>? apps = await _host.MemberClient.GetFromJsonAsync<List<ConnectedApp>>("/api/users/me/connections");

            Assert.Equal(HttpStatusCode.OK, withKey);
            Assert.Empty(apps!);
        }
    }
}
