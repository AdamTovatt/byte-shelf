using System.Net;
using System.Net.Http.Json;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Connections.Models;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelf.Server.Users.Models;
using ByteShelf.Server.Users.Repositories;
using ByteShelf.Server.Users.Services;
using ByteShelfCommon;
using EasyReasy.Database;
using Microsoft.Extensions.DependencyInjection;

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
        public async Task Start_PlainHttpElsewhere_KeysStillWork()
        {
            using HttpClient key = await _host.CreateKeyClientAsync("docs", ShelfPermission.Read);

            HttpStatusCode withKey = (await key.GetAsync("/api/shelves/docs")).StatusCode;

            Assert.Equal(HttpStatusCode.OK, withKey);
        }

        // Why the connected apps API stays when connecting is off: an app connected while the address could be
        // an issuer can still be seen and ended.
        [Fact]
        public async Task Start_PlainHttpElsewhere_AConnectionMadeBeforeIsListedAndEnded()
        {
            Guid connectionId = await ConnectedBeforeAsync();

            List<ConnectedApp> listed = (await _host.MemberClient.GetFromJsonAsync<List<ConnectedApp>>("/api/users/me/connections"))!;
            HttpStatusCode ended = (await _host.MemberClient.DeleteAsync($"/api/users/me/connections/{connectionId}")).StatusCode;
            List<ConnectedApp> afterwards = (await _host.MemberClient.GetFromJsonAsync<List<ConnectedApp>>("/api/users/me/connections"))!;

            Assert.Equal(connectionId, Assert.Single(listed).Id);
            Assert.Equal(HttpStatusCode.NoContent, ended);
            Assert.Empty(afterwards);
        }

        /// <summary>A connection of the member's to read docs, used just now, as if made before connecting was turned off.</summary>
        private async Task<Guid> ConnectedBeforeAsync()
        {
            using IServiceScope scope = _host.Services.CreateScope();
            UserCredentials credentials = (await scope.ServiceProvider.GetRequiredService<IUserLoginRepository>().GetCredentialsByUserIdAsync(_host.MemberId))!;
            Guid docs = (await _host.AdminClient.GetFromJsonAsync<List<ShelfInfo>>("/api/shelves"))!.Single(shelf => shelf.Name == "docs").Id;
            IConnectionRepository connections = scope.ServiceProvider.GetRequiredService<IConnectionRepository>();
            Connection connection = new Connection
            {
                Id = Guid.NewGuid(),
                UserId = _host.MemberId,
                ClientId = "https://agent.example/client.json",
                ClientName = "Agent",
                ApprovedAt = DateTimeOffset.UtcNow,
                CredentialStamp = CredentialStamp.Of(credentials.PasswordHash),
                Shelves = [new ConnectionShelf(docs, "docs", ShelfPermission.Read)],
            };

            await using IDbTransactionSession session = await scope.ServiceProvider.GetRequiredService<IDbSessionFactory>().CreateSessionWithTransactionAsync();
            Assert.True(await connections.InsertAsync(connection, requestHash: new string('a', 64), session));
            await connections.MarkUsedAsync(connection.Id, DateTimeOffset.UtcNow, session);
            await session.CommitAsync();
            return connection.Id;
        }
    }
}
