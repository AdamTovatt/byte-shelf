using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ByteShelf.Server.Access.Auth;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Connections;
using ByteShelf.Server.Connections.Models;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfCommon;
using EasyReasy.Auth;
using EasyReasy.Auth.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;

namespace ByteShelf.Server.Tests.Connections
{
    /// <summary>
    /// An MCP client signing in through OAuth and becoming a user's connection, driven end to end over the
    /// in-memory server the way the client and the consent page do: approval, what the connection reaches,
    /// what ending it or the user's lost access does, refresh and its reuse detection.
    /// </summary>
    public sealed class ConnectionFlowTests : IAsyncLifetime
    {
        private const string ClientName = "Test agent";
        private const string RedirectUri = "https://claude.ai/api/mcp/auth_callback";

        /// <summary>The resource MCP clients name: /mcp on the address the test server runs at, none being configured.</summary>
        private static readonly string Resource = new Uri(new Uri(PublicAddress.DevelopmentUrl), "mcp").AbsoluteUri;

        private ServerTestHost _host = null!;
        private OAuthTestClient _oauth = null!;
        private HttpClient _oauthHttp = null!;
        private ShelfInfo _docs = null!;
        private ShelfInfo _other = null!;

        public async Task InitializeAsync()
        {
            _host = await ServerTestHost.StartAsync();
            _docs = await _host.CreateShelfAsync("docs");
            _other = await _host.CreateShelfAsync("other");
            await _host.GrantMemberAsync("docs", ShelfAccessPermission.ReadWrite);
            await _host.PutAsAdminAsync("docs", "/a.txt", Encoding.UTF8.GetBytes("hello"), "text/plain");
            _oauthHttp = _host.CreateClient();
            _oauth = new OAuthTestClient(_oauthHttp);
        }

        public async Task DisposeAsync()
        {
            _oauthHttp.Dispose();
            await _host.DisposeAsync();
        }

        [Fact]
        public async Task Connect_ApprovedShelf_ListsItAndCallsToolsThere()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            await using McpClient mcp = await ConnectMcpAsync(connected.Tokens.AccessToken);

            IList<McpClientTool> tools = await mcp.ListToolsAsync();
            string listing = TextOf(await mcp.CallToolAsync("list_directory", new Dictionary<string, object?> { ["path"] = "/" }));

            Assert.Contains(tools, tool => tool.Name == "upload_file");
            Assert.Contains("a.txt", listing, StringComparison.Ordinal);
            Assert.Equal(new[] { "docs" }, (await ShelvesOfAsync(connected.Tokens.AccessToken)).Select(shelf => shelf.Name));
        }

        [Fact]
        public async Task Connect_AnotherShelf_IsNotFound()
        {
            await _host.GrantMemberAsync("other", ShelfAccessPermission.ReadWrite);
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);

            HttpResponseMessage response = await client.GetAsync("/api/shelves/other");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        public async Task Connect_ReadCeiling_RefusesAWriteTheUserCouldMake()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.Read);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);
            await using McpClient mcp = await ConnectMcpAsync(connected.Tokens.AccessToken);

            HttpResponseMessage write = await PutAsync(client, "/b.txt");
            IList<McpClientTool> tools = await mcp.ListToolsAsync();

            Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
            Assert.DoesNotContain(tools, tool => tool.Name == "upload_file");
            Assert.Equal(ShelfPermission.Read, Assert.Single(await ShelvesOfAsync(connected.Tokens.AccessToken)).Permission);
            Assert.Equal(HttpStatusCode.OK, (await PutAsync(_host.MemberClient, "/b.txt")).StatusCode);
        }

        [Fact]
        public async Task Connect_AddOnlyCeiling_AddsButNeverOverwrites()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.AddOnly);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);

            HttpStatusCode add = (await PutAsync(client, "/b.txt")).StatusCode;
            HttpStatusCode overwrite = (await PutAsync(client, "/a.txt", overwrite: true)).StatusCode;
            HttpStatusCode userOverwrites = (await PutAsync(_host.MemberClient, "/a.txt", overwrite: true)).StatusCode;

            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.OK), (add, overwrite, userOverwrites));
        }

        [Fact]
        public async Task Connect_UserLosesTheGrant_IsRefused()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);
            (await _host.AdminClient.DeleteAsync($"/api/shelves/docs/access/{_host.MemberId}")).EnsureSuccessStatusCode();

            HttpResponseMessage response = await client.GetAsync("/api/shelves/docs");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Empty(await ShelvesOfAsync(connected.Tokens.AccessToken));
        }

        [Fact]
        public async Task Connect_UserDropsToRead_HoldsTheConnectionToRead()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);
            await _host.GrantMemberAsync("docs", ShelfAccessPermission.Read);

            HttpResponseMessage write = await PutAsync(client, "/b.txt");

            Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
            Assert.Equal(ShelfPermission.Read, Assert.Single(await ShelvesOfAsync(connected.Tokens.AccessToken)).Permission);
        }

        [Fact]
        public async Task Connect_Ended_RefusesItsAccessTokenAndItsRefresh()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);

            await EndAsync(_host.MemberClient, await OnlyConnectionIdAsync(_host.MemberClient));

            HttpResponseMessage response = await client.GetAsync("/api/shelves");
            OAuthTestFlowException refresh = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!));

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Contains("error=\"invalid_token\"", Assert.Single(response.Headers.WwwAuthenticate).ToString(), StringComparison.Ordinal);
            Assert.Equal("invalid_grant", refresh.Error);
            Assert.Empty(await ConnectedAppsAsync(_host.MemberClient));
        }

        [Fact]
        public async Task Connect_Ended_DeletesItsRowAndItsRefreshTokens()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            Guid connectionId = await OnlyConnectionIdAsync(_host.MemberClient);

            await EndAsync(_host.MemberClient, connectionId);

            using IServiceScope scope = _host.Services.CreateScope();
            Connection? connection = await scope.ServiceProvider.GetRequiredService<IConnectionRepository>().GetAsync(connectionId);
            OAuthRefreshToken? refreshToken = await scope.ServiceProvider.GetRequiredService<IOAuthServerStore>().GetRefreshTokenAsync(SecureToken.Hash(connected.Tokens.RefreshToken!));
            Assert.Null(connection);
            Assert.Null(refreshToken);
        }

        // The library may be issuing a token as the user ends its connection: storing it must not fail on the
        // connection's reference, and must store nothing that a refresh could use.
        [Fact]
        public async Task Store_RefreshTokenOfAConnectionEnded_StoresNothing()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using IServiceScope scope = _host.Services.CreateScope();
            IOAuthServerStore store = scope.ServiceProvider.GetRequiredService<IOAuthServerStore>();
            OAuthRefreshToken issued = (await store.GetRefreshTokenAsync(SecureToken.Hash(connected.Tokens.RefreshToken!)))!;
            await EndAsync(_host.MemberClient, await OnlyConnectionIdAsync(_host.MemberClient));

            await store.StoreRefreshTokenAsync(new OAuthRefreshToken
            {
                TokenHash = SecureToken.Hash("issued-as-it-ended"),
                FamilyId = issued.FamilyId,
                GrantId = issued.GrantId,
                ClientId = issued.ClientId,
                Subject = issued.Subject,
                AuthType = issued.AuthType,
                SerializedClaims = issued.SerializedClaims,
                SerializedRoles = issued.SerializedRoles,
                CreatedAt = issued.CreatedAt,
                ExpiresAt = issued.ExpiresAt,
            });

            Assert.Null(await store.GetRefreshTokenAsync(SecureToken.Hash("issued-as-it-ended")));
        }

        // As a refresh token: ending takes the codes approved for the connection, and one the library issues as
        // the connection ends is not stored.
        [Fact]
        public async Task Store_CodeOfAConnectionEnded_StoresNothing()
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);
            string code = await _oauth.ApproveAsync(authorization, TokenOf(_host.MemberClient), Approval((_docs.Id, ShelfPermission.Read)));
            using IServiceScope scope = _host.Services.CreateScope();
            IOAuthServerStore store = scope.ServiceProvider.GetRequiredService<IOAuthServerStore>();
            OAuthAuthorizationCode approved = (await store.GetAuthorizationCodeAsync(SecureToken.Hash(code)))!;
            await EndAsync(_host.MemberClient, (await ConnectionOfAsync(authorization))!.Id);

            await store.StoreAuthorizationCodeAsync(new OAuthAuthorizationCode
            {
                CodeHash = SecureToken.Hash("issued-as-it-ended"),
                FamilyId = approved.FamilyId,
                GrantId = approved.GrantId,
                ClientId = approved.ClientId,
                Subject = approved.Subject,
                AuthType = approved.AuthType,
                SerializedClaims = approved.SerializedClaims,
                SerializedRoles = approved.SerializedRoles,
                RedirectUri = approved.RedirectUri,
                Resource = approved.Resource,
                CodeChallenge = approved.CodeChallenge,
                ExpiresAt = approved.ExpiresAt,
            });

            Assert.Null(await store.GetAuthorizationCodeAsync(SecureToken.Hash(code)));
            Assert.Null(await store.GetAuthorizationCodeAsync(SecureToken.Hash("issued-as-it-ended")));
        }

        [Fact]
        public async Task Connect_Ended_EndsTheLinksItMade()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);
            HttpResponseMessage made = await client.PostAsync("/api/shelves/docs/share-link?path=/a.txt", null);
            made.EnsureSuccessStatusCode();
            string code = ServerTestHost.SecretOf((await made.Content.ReadFromJsonAsync<ShareLink>())!.Url);
            Assert.Equal(HttpStatusCode.OK, (await _host.AnonymousClient.GetAsync($"/s/{code}")).StatusCode);

            await EndAsync(_host.MemberClient, await OnlyConnectionIdAsync(_host.MemberClient));

            Assert.Equal(HttpStatusCode.NotFound, (await _host.AnonymousClient.GetAsync($"/s/{code}")).StatusCode);
            Assert.Equal("[]", await _host.MemberClient.GetStringAsync("/api/shelves/docs/links"));
        }

        [Fact]
        public async Task Connect_LinkItMade_IsListedAsTheConnectionByTheAppsName()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);
            (await client.PostAsync("/api/shelves/docs/share-link?path=/a.txt", null)).EnsureSuccessStatusCode();

            using JsonDocument links = JsonDocument.Parse(await _host.MemberClient.GetStringAsync("/api/shelves/docs/links"));
            JsonElement maker = Assert.Single(links.RootElement.EnumerateArray()).GetProperty("createdBy");

            Assert.Equal(("connection", ClientName, false), (maker.GetProperty("kind").GetString(), maker.GetProperty("name").GetString(), maker.GetProperty("isCaller").GetBoolean()));
        }

        [Fact]
        public async Task Connect_AdminsConnection_CannotAdminister()
        {
            Connected connected = await ConnectAsync(TokenOf(_host.AdminClient), Approval((_docs.Id, ShelfPermission.ReadWrite)));
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);

            HttpResponseMessage rename = await client.PutAsJsonAsync("/api/shelves/docs", new UpdateShelfRequest { Name = "renamed" });
            HttpResponseMessage create = await client.PostAsJsonAsync("/api/shelves", new CreateShelfRequest { Name = "made" });

            Assert.Equal(HttpStatusCode.Forbidden, rename.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, create.StatusCode);
            Assert.Equal(ShelfPermission.ReadWrite, Assert.Single(await ShelvesOfAsync(connected.Tokens.AccessToken)).Permission);
        }

        [Fact]
        public async Task Connect_AdminsConnection_ReachesOnlyTheShelvesPicked()
        {
            Connected connected = await ConnectAsync(TokenOf(_host.AdminClient), Approval((_other.Id, ShelfPermission.Read)));

            Assert.Equal(new[] { "other" }, (await ShelvesOfAsync(connected.Tokens.AccessToken)).Select(shelf => shelf.Name));
        }

        [Theory]
        [InlineData("/api/users/me")]
        [InlineData("/api/users")]
        [InlineData("/api/users/me/connections")]
        public async Task Connect_TokenOnUserAndAdminEndpoints_Returns401(string path)
        {
            Connected connected = await ConnectAsync(TokenOf(_host.AdminClient), Approval((_docs.Id, ShelfPermission.ReadWrite)));
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);

            HttpResponseMessage response = await client.GetAsync(path);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Refresh_GivesTokensThatWork()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);

            OAuthTestTokens refreshed = await _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!);

            Assert.NotEqual(connected.Tokens.RefreshToken, refreshed.RefreshToken);
            Assert.Equal(new[] { "docs" }, (await ShelvesOfAsync(refreshed.AccessToken)).Select(shelf => shelf.Name));
        }

        [Fact]
        public async Task Refresh_ReusedToken_IsRefusedAndEndsItsFamily()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            OAuthTestTokens refreshed = await _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!);

            OAuthTestFlowException reused = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!));
            OAuthTestFlowException next = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.RefreshAsync(connected.Client, refreshed.RefreshToken!));

            Assert.Equal(("invalid_grant", "invalid_grant"), (reused.Error, next.Error));
        }

        [Fact]
        public async Task Approve_ShelfTheUserDoesNotReach_IsRefused()
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);

            OAuthTestFlowException refused = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.ApproveAsync(authorization, TokenOf(_host.MemberClient), Approval((_other.Id, ShelfPermission.Read))));

            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Empty(await ConnectedAppsAsync(_host.MemberClient));
        }

        [Fact]
        public async Task Approve_NoShelf_IsRefused()
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);

            OAuthTestFlowException refused = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.ApproveAsync(authorization, TokenOf(_host.MemberClient), new { shelves = Array.Empty<object>() }));

            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        [Fact]
        public async Task ConnectedApps_ListsTheUsersOwnWithTheirShelves()
        {
            await ConnectMemberAsync(ShelfPermission.AddOnly);
            await ConnectAsync(TokenOf(_host.AdminClient), Approval((_other.Id, ShelfPermission.Read)));

            ConnectedApp app = Assert.Single(await ConnectedAppsAsync(_host.MemberClient));

            Assert.Equal(ClientName, app.Name);
            ConnectedAppShelf shelf = Assert.Single(app.Shelves);
            Assert.Equal(("docs", ShelfPermission.AddOnly), (shelf.Shelf, shelf.Permission));
        }

        [Fact]
        public async Task ConnectedApps_EndingSomeoneElses_IsNotFoundAndKeepsIt()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            Guid connectionId = await OnlyConnectionIdAsync(_host.MemberClient);

            HttpResponseMessage response = await _host.AdminClient.DeleteAsync($"/api/users/me/connections/{connectionId}");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Single(await ShelvesOfAsync(connected.Tokens.AccessToken));
        }

        [Fact]
        public async Task Sweep_ClientWithATokenLeft_KeepsItAndTheConnectionWorks()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            DateTime later = DateTime.UtcNow.AddMinutes(1);

            await SweepAsync(DateTime.UtcNow, clientsRegisteredBefore: later);

            using IServiceScope scope = _host.Services.CreateScope();
            IOAuthServerStore store = scope.ServiceProvider.GetRequiredService<IOAuthServerStore>();
            OAuthRefreshToken? token = await store.GetRefreshTokenAsync(SecureToken.Hash(connected.Tokens.RefreshToken!));
            OAuthClient? client = await store.GetClientAsync(connected.Client.ClientId);
            OAuthTestTokens refreshed = await _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!);

            Assert.NotNull(token);
            Assert.NotNull(client);
            Assert.Equal(new[] { "docs" }, (await ShelvesOfAsync(refreshed.AccessToken)).Select(shelf => shelf.Name));
        }

        [Fact]
        public async Task Sweep_PastTheRefreshTokensLife_DeletesItAndThenItsClient()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            DateTime later = DateTime.UtcNow + ConnectionAuthorizationServer.RefreshTokenLifetime + TimeSpan.FromMinutes(1);

            await SweepAsync(later, clientsRegisteredBefore: later);

            using IServiceScope scope = _host.Services.CreateScope();
            IOAuthServerStore store = scope.ServiceProvider.GetRequiredService<IOAuthServerStore>();
            OAuthRefreshToken? token = await store.GetRefreshTokenAsync(SecureToken.Hash(connected.Tokens.RefreshToken!));
            OAuthClient? client = await store.GetClientAsync(connected.Client.ClientId);
            OAuthTestFlowException refresh = await Assert.ThrowsAsync<OAuthTestFlowException>(() => _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!));

            Assert.Null(token);
            Assert.Null(client);
            // The client is gone with its last token, so the refresh is refused for the client before its token is read.
            Assert.Equal("invalid_client", refresh.Error);
        }

        [Fact]
        public async Task Sweep_ApprovalNeverRedeemed_DeletesItsConnection()
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);
            await _oauth.ApproveAsync(authorization, TokenOf(_host.MemberClient), Approval((_docs.Id, ShelfPermission.Read)));
            Connection? approved = await ConnectionOfAsync(authorization);
            DateTime later = DateTime.UtcNow + TimeSpan.FromDays(1);

            await SweepAsync(later, clientsRegisteredBefore: later);

            Assert.NotNull(approved);
            Assert.Null(await ConnectionOfAsync(authorization));
        }

        [Fact]
        public async Task Connect_TokenTheServerDidNotSign_Returns401InvalidToken()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            JsonWebToken real = new JsonWebTokenHandler().ReadJsonWebToken(connected.Tokens.AccessToken);
            string forged = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = real.Issuer,
                Audience = real.Audiences.Single(),
                Claims = real.Claims.Where(claim => claim.Type is not ("iss" or "aud" or "exp" or "nbf" or "iat")).ToDictionary(claim => claim.Type, claim => (object)claim.Value),
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)), SecurityAlgorithms.HmacSha256),
            });
            using HttpClient client = _host.CreateClient(forged);

            HttpResponseMessage response = await client.GetAsync("/api/shelves");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Contains("error=\"invalid_token\"", Assert.Single(response.Headers.WwwAuthenticate).ToString(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task Approve_NeverRedeemed_IsNotListedUntilRedeemed()
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);
            string code = await _oauth.ApproveAsync(authorization, TokenOf(_host.MemberClient), Approval((_docs.Id, ShelfPermission.Read)));

            List<ConnectedApp> approvedOnly = await ConnectedAppsAsync(_host.MemberClient);
            await _oauth.RedeemCodeAsync(authorization, code);
            List<ConnectedApp> redeemed = await ConnectedAppsAsync(_host.MemberClient);

            Assert.Empty(approvedOnly);
            ConnectedApp app = Assert.Single(redeemed);
            Assert.True(app.LastUsedAt >= app.ApprovedAt);
        }

        [Fact]
        public async Task Approve_ShelfPickedTwice_IsRefused()
        {
            OAuthTestFlowException refused = await ApproveRefusedAsync(TokenOf(_host.MemberClient), Approval((_docs.Id, ShelfPermission.Read), (_docs.Id, ShelfPermission.ReadWrite)));

            Assert.Equal((HttpStatusCode.Forbidden, "Pick each shelf once."), (refused.StatusCode, refused.ErrorDescription));
        }

        [Fact]
        public async Task Approve_PermissionThatIsNone_IsRefused()
        {
            OAuthTestFlowException refused = await ApproveRefusedAsync(TokenOf(_host.MemberClient), new { shelves = new[] { new { shelfId = _docs.Id, permission = 7 } } });

            Assert.Equal((HttpStatusCode.Forbidden, "Pick read, add only or read and write for each shelf."), (refused.StatusCode, refused.ErrorDescription));
        }

        [Theory]
        [InlineData("a list")]
        [InlineData("shelves that are not a list")]
        [InlineData("a permission that is no name")]
        public async Task Approve_BodyNotAnApproval_IsRefusedAsNoShelf(string shape)
        {
            object body = shape switch
            {
                "a list" => new[] { _docs.Id },
                "shelves that are not a list" => new { shelves = "docs" },
                _ => new { shelves = new[] { new { shelfId = _docs.Id, permission = "admin" } } },
            };

            OAuthTestFlowException refused = await ApproveRefusedAsync(TokenOf(_host.MemberClient), body);

            Assert.Equal((HttpStatusCode.Forbidden, "Pick at least one shelf for the app to reach."), (refused.StatusCode, refused.ErrorDescription));
        }

        // The web client's consent page reads these answers with types of its own (services/connectionService.ts),
        // since the library's endpoints are outside the API description; this holds them to the names it reads.
        [Fact]
        public async Task ConsentPage_RequestAndRefusal_AreAnsweredAsTheWebClientReadsThem()
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);
            string request = $"/oauth/authorize/requests/{Uri.EscapeDataString(authorization.RequestId)}";

            using JsonDocument details = JsonDocument.Parse(await _host.MemberClient.GetStringAsync(request));
            using HttpResponseMessage refused = await _host.MemberClient.PostAsJsonAsync($"{request}/approve", new { shelves = Array.Empty<object>() });
            using JsonDocument refusal = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            using HttpResponseMessage denied = await _host.MemberClient.PostAsync($"{request}/deny", null);
            using JsonDocument denial = JsonDocument.Parse(await denied.Content.ReadAsStringAsync());
            using HttpResponseMessage askedAgain = await _host.MemberClient.GetAsync(request);
            using HttpResponseMessage approvedAfter = await _host.MemberClient.PostAsJsonAsync($"{request}/approve", Approval((_docs.Id, ShelfPermission.Read)));
            using HttpResponseMessage unknown = await _host.MemberClient.GetAsync("/oauth/authorize/requests/no-such-request");

            JsonElement asked = details.RootElement;
            JsonElement asking = asked.GetProperty("client");
            Assert.Equal(client.ClientId, asking.GetProperty("clientId").GetString());
            Assert.Equal(ClientName, asking.GetProperty("clientName").GetString());
            // A registered client has no metadata document host, and the library leaves an absent value out.
            Assert.False(asking.TryGetProperty("metadataDocumentHost", out _));
            Assert.Equal(RedirectUri, asked.GetProperty("redirectUri").GetString());
            Assert.Equal(JsonValueKind.String, asked.GetProperty("expiresAt").ValueKind);

            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("Pick at least one shelf for the app to reach.", refusal.RootElement.GetProperty("detail").GetString());

            Assert.Equal(HttpStatusCode.OK, denied.StatusCode);
            Assert.StartsWith($"{RedirectUri}?", denial.RootElement.GetProperty("redirectUri").GetString());

            // A request answered, or one never made, is not found: the page tells the user to start again from the app.
            Assert.Equal(HttpStatusCode.NotFound, askedAgain.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, approvedAfter.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        [Fact]
        public async Task Approve_SameRequestAgain_IsRefusedAndKeepsOneConnection()
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);
            string code = await _oauth.ApproveAsync(authorization, TokenOf(_host.MemberClient), Approval((_docs.Id, ShelfPermission.Read)));

            await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.ApproveAsync(authorization, TokenOf(_host.MemberClient), Approval((_docs.Id, ShelfPermission.ReadWrite))));
            await _oauth.RedeemCodeAsync(authorization, code);

            ConnectedAppShelf shelf = Assert.Single(Assert.Single(await ConnectedAppsAsync(_host.MemberClient)).Shelves);
            Assert.Equal(ShelfPermission.Read, shelf.Permission);
        }

        [Fact]
        public async Task Start_AcceptsConnectionsThroughTheLibrarysScheme()
        {
            ProgramCallerAuthenticationOptions options = _host.Services.GetRequiredService<IOptionsMonitor<ProgramCallerAuthenticationOptions>>().Get(ProgramCallerAuthentication.Scheme);

            await ProgramCallerAuthenticationHandler.EnsureConnectionSchemeAsync(_host.Services.GetRequiredService<IAuthenticationSchemeProvider>(), options);

            Assert.True(options.AcceptsConnections);
        }

        [Fact]
        public async Task Approve_RequestAnotherUserApproved_IsRefused()
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);
            await _oauth.ApproveAsync(authorization, TokenOf(_host.MemberClient), Approval((_docs.Id, ShelfPermission.Read)));

            OAuthTestFlowException refused = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.ApproveAsync(authorization, TokenOf(_host.AdminClient), Approval((_docs.Id, ShelfPermission.ReadWrite))));

            // The library knows the request is completed and refuses before asking the grant handler, whose own
            // refusal of another user's approval covers the two approving at once.
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.Equal(_host.MemberId, (await ConnectionOfAsync(authorization))?.UserId);
        }

        [Fact]
        public async Task Connect_UserDeleted_RefusesItsTokenAndItsRefresh()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);

            (await _host.AdminClient.DeleteAsync($"/api/users/{_host.MemberId}")).EnsureSuccessStatusCode();

            HttpResponseMessage response = await client.GetAsync("/api/shelves");
            OAuthTestFlowException refresh = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!));

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("invalid_grant", refresh.Error);
        }

        [Fact]
        public async Task Links_ConnectionThatMayOnlyRead_ListsAndRevokesOnlyItsOwn()
        {
            HttpResponseMessage usersLink = await _host.MemberClient.PostAsync("/api/shelves/docs/share-link?path=/a.txt", null);
            Guid usersLinkId = (await usersLink.Content.ReadFromJsonAsync<ShareLink>())!.Id;
            Connected connected = await ConnectMemberAsync(ShelfPermission.Read);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);
            Guid ownLinkId = (await (await client.PostAsync("/api/shelves/docs/share-link?path=/a.txt", null)).Content.ReadFromJsonAsync<ShareLink>())!.Id;

            using JsonDocument listed = JsonDocument.Parse(await client.GetStringAsync("/api/shelves/docs/links"));
            HttpStatusCode revokeUsers = (await client.DeleteAsync($"/api/shelves/docs/links/{usersLinkId}")).StatusCode;
            HttpStatusCode revokeOwn = (await client.DeleteAsync($"/api/shelves/docs/links/{ownLinkId}")).StatusCode;

            Assert.Equal(new[] { ownLinkId }, listed.RootElement.EnumerateArray().Select(link => link.GetProperty("id").GetGuid()));
            Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NoContent), (revokeUsers, revokeOwn));
        }

        [Fact]
        public async Task Mcp_ReadOnlyConnection_PointsOnlyToShare()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.Read);
            await using McpClient mcp = await ConnectMcpAsync(connected.Tokens.AccessToken);

            string instructions = mcp.ServerInstructions!;

            Assert.Contains("share makes a link a shell fetches it from", instructions, StringComparison.Ordinal);
            Assert.DoesNotContain("create_upload_link makes a link a shell stores", instructions, StringComparison.Ordinal);
            Assert.DoesNotContain("BYTESHELF_KEY", instructions, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Mcp_WithoutAToken_ChallengesWithTheResourceMetadata()
        {
            HttpResponseMessage response = await _host.AnonymousClient.PostAsync("/mcp", JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }));

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Contains("resource_metadata=", Assert.Single(response.Headers.WwwAuthenticate).ToString(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task Mcp_Connection_InstructionsCarryNoCredentialedCommand()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            await using McpClient mcp = await ConnectMcpAsync(connected.Tokens.AccessToken);

            string instructions = mcp.ServerInstructions!;

            Assert.Contains("connection", instructions, StringComparison.Ordinal);
            Assert.DoesNotContain("BYTESHELF_KEY", instructions, StringComparison.Ordinal);
            Assert.DoesNotContain("Authorization", instructions, StringComparison.Ordinal);
            Assert.Contains("create_upload_link", instructions, StringComparison.Ordinal);
        }

        /// <summary>A client registered, approved by the member on docs with <paramref name="ceiling"/>, and its tokens.</summary>
        private Task<Connected> ConnectMemberAsync(ShelfPermission ceiling)
        {
            return ConnectAsync(TokenOf(_host.MemberClient), Approval((_docs.Id, ceiling)));
        }

        private async Task<Connected> ConnectAsync(string userToken, object approval)
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestTokens tokens = await _oauth.ConnectAsync(client, userToken, approval, resource: Resource);
            return new Connected(client, tokens);
        }

        private static object Approval(params (Guid ShelfId, ShelfPermission Permission)[] shelves)
        {
            return new ConnectionApproval
            {
                Shelves = shelves.Select(shelf => new ConnectionShelfChoice { ShelfId = shelf.ShelfId, Permission = shelf.Permission }).ToList(),
            };
        }

        private async Task<OAuthTestFlowException> ApproveRefusedAsync(string userToken, object approval)
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);
            return await Assert.ThrowsAsync<OAuthTestFlowException>(() => _oauth.ApproveAsync(authorization, userToken, approval));
        }

        /// <summary>The connection approved on the authorization's request; null when none is stored, or it was ended.</summary>
        private async Task<Connection?> ConnectionOfAsync(OAuthTestAuthorization authorization)
        {
            using IServiceScope scope = _host.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IConnectionRepository>().GetByRequestAsync(SecureToken.Hash(authorization.RequestId));
        }

        private async Task SweepAsync(DateTime now, DateTime clientsRegisteredBefore)
        {
            using IServiceScope scope = _host.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IOAuthServerStore>().DeleteExpiredAsync(now, clientsRegisteredBefore);
        }

        private static string TokenOf(HttpClient signedIn)
        {
            return signedIn.DefaultRequestHeaders.Authorization!.Parameter!;
        }

        private async Task<List<ShelfInfo>> ShelvesOfAsync(string accessToken)
        {
            using HttpClient client = _host.CreateClient(accessToken);
            return (await client.GetFromJsonAsync<List<ShelfInfo>>("/api/shelves"))!;
        }

        private static Task<HttpResponseMessage> PutAsync(HttpClient client, string path, bool overwrite = false)
        {
            ByteArrayContent body = new ByteArrayContent(Encoding.UTF8.GetBytes("new")) { Headers = { ContentType = new MediaTypeHeaderValue("text/plain") } };
            string query = $"path={Uri.EscapeDataString(path)}" + (overwrite ? "&overwrite=true" : string.Empty);
            return client.PutAsync($"/api/shelves/docs/content?{query}", body);
        }

        private static async Task<Guid> OnlyConnectionIdAsync(HttpClient signedIn)
        {
            return Assert.Single(await ConnectedAppsAsync(signedIn)).Id;
        }

        private static async Task<List<ConnectedApp>> ConnectedAppsAsync(HttpClient signedIn)
        {
            return (await signedIn.GetFromJsonAsync<List<ConnectedApp>>("/api/users/me/connections"))!;
        }

        private static async Task EndAsync(HttpClient signedIn, Guid connectionId)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await signedIn.DeleteAsync($"/api/users/me/connections/{connectionId}")).StatusCode);
        }

        private Task<McpClient> ConnectMcpAsync(string accessToken)
        {
            HttpClientTransportOptions options = new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {accessToken}" },
            };

            return McpClient.CreateAsync(new HttpClientTransport(options, _host.CreateClient(), ownsHttpClient: true));
        }

        private static string TextOf(ModelContextProtocol.Protocol.CallToolResult result)
        {
            string text = string.Concat(result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(block => block.Text));
            Assert.True(result.IsError != true, $"The tool failed: {text}");
            return text;
        }

        private sealed record Connected(OAuthTestRegisteredClient Client, OAuthTestTokens Tokens);
    }
}
