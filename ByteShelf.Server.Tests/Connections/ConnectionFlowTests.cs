using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ByteShelf.Server.Access.Auth;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Access.Services;
using ByteShelf.Server.Connections;
using ByteShelf.Server.Connections.Models;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Users.Models;
using ByteShelf.Server.Users.Repositories;
using ByteShelf.Server.Users.Services;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfCommon;
using EasyReasy.Auth;
using EasyReasy.Auth.Testing;
using EasyReasy.Database;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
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

        private const string NewPassword = "a-new-password-for-tests";

        /// <summary>A PKCE verifier of the right shape that is not the authorization's.</summary>
        private const string WrongVerifier = "not-the-verifier-not-the-verifier-not-the-verifier";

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
            (OAuthTestAuthorization authorization, string code) = await ApproveMemberAsync();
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
        public async Task Connect_ReactionItGives_IsItsUsersOwn()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.Read);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);
            await TestReactions.ReactAsync(client, "docs", "/a.txt", FileReaction.Love);

            GivenReaction toMember = Assert.Single((await _host.MemberClient.GetFromJsonAsync<IReadOnlyList<GivenReaction>>("/api/shelves/docs/files/reactions?path=/a.txt"))!);
            ShelfFile record = (await client.GetFromJsonAsync<ShelfFile>("/api/shelves/docs/files?path=/a.txt"))!;
            DirectoryListing listing = (await client.GetFromJsonAsync<DirectoryListing>("/api/shelves/docs/entries?path=/"))!;
            FileSearchResults found = (await client.GetFromJsonAsync<FileSearchResults>("/api/shelves/docs/search?myReaction=love"))!;

            Assert.Equal((ReactorKind.User, ServerTestHost.MemberName, true), (toMember.ReactorKind, toMember.ReactorName, toMember.Mine));
            Assert.Equal(["love 1 mine"], TestReactions.CountsOf(record));
            Assert.Equal(["love 1 mine"], TestReactions.CountsOf(Assert.Single(listing.Files, file => file.Name == "a.txt")));
            Assert.Equal(["a.txt"], found.Files.Select(file => file.Name));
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
        public async Task Refresh_ReusedToken_IsRefusedAndEndsTheConnection()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            OAuthTestTokens refreshed = await _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!);
            using HttpClient client = _host.CreateClient(refreshed.AccessToken);

            OAuthTestFlowException reused = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!));
            OAuthTestFlowException next = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.RefreshAsync(connected.Client, refreshed.RefreshToken!));
            HttpResponseMessage response = await client.GetAsync("/api/shelves");

            Assert.Equal(("invalid_grant", "invalid_grant"), (reused.Error, next.Error));
            // Its access token stops at once rather than at its expiry, and its user no longer sees it.
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Empty(await ConnectedAppsAsync(_host.MemberClient));
        }

        [Fact]
        public async Task Revoke_RefreshToken_EndsTheConnection()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);

            await _oauth.RevokeAsync(connected.Client, connected.Tokens.RefreshToken!);
            HttpResponseMessage response = await client.GetAsync("/api/shelves");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Empty(await ConnectedAppsAsync(_host.MemberClient));
        }

        [Fact]
        public async Task Redeem_CodePresentedTwice_EndsTheConnection()
        {
            (OAuthTestAuthorization authorization, string code) = await ApproveMemberAsync();
            OAuthTestTokens tokens = await _oauth.RedeemCodeAsync(authorization, code);
            using HttpClient connection = _host.CreateClient(tokens.AccessToken);

            OAuthTestFlowException again = await Assert.ThrowsAsync<OAuthTestFlowException>(() => _oauth.RedeemCodeAsync(authorization, code));
            HttpResponseMessage response = await connection.GetAsync("/api/shelves");

            Assert.Equal("invalid_grant", again.Error);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Null(await ConnectionOfAsync(authorization));
        }

        // The code is used up by the refused redemption, so presenting it again is a second presentation: no
        // refresh token was ever stored, so the code alone leads to the connection.
        [Fact]
        public async Task Redeem_CodeRefusedThenPresentedAgain_EndsTheConnection()
        {
            (OAuthTestAuthorization authorization, string code) = await ApproveMemberAsync();
            await Assert.ThrowsAsync<OAuthTestFlowException>(() => _oauth.RedeemCodeAsync(authorization, code, codeVerifier: WrongVerifier));

            OAuthTestFlowException again = await Assert.ThrowsAsync<OAuthTestFlowException>(() => _oauth.RedeemCodeAsync(authorization, code));

            Assert.Equal("invalid_grant", again.Error);
            Assert.Null(await ConnectionOfAsync(authorization));
        }

        [Fact]
        public async Task Redeem_WrongVerifier_LeavesTheConnectionUnusedAndUnlisted()
        {
            (OAuthTestAuthorization authorization, string code) = await ApproveMemberAsync();

            OAuthTestFlowException refused = await Assert.ThrowsAsync<OAuthTestFlowException>(() => _oauth.RedeemCodeAsync(authorization, code, codeVerifier: WrongVerifier));

            Connection? connection = await ConnectionOfAsync(authorization);
            Assert.Equal("invalid_grant", refused.Error);
            Assert.NotNull(connection);
            Assert.Null(connection.LastUsedAt);
            Assert.Empty(await ConnectedAppsAsync(_host.MemberClient));
        }

        [Fact]
        public async Task ConnectedApps_PastItsLastRefreshTokensLife_IsNotListedBeforeTheSweep()
        {
            await ConnectMemberAsync(ShelfPermission.Read);
            Guid connectionId = await OnlyConnectionIdAsync(_host.MemberClient);
            using IServiceScope scope = _host.Services.CreateScope();
            await using (IDbTransactionSession session = await scope.ServiceProvider.GetRequiredService<IDbSessionFactory>().CreateSessionWithTransactionAsync())
            {
                DateTimeOffset lapsed = DateTimeOffset.UtcNow - ConnectionAuthorizationServer.RefreshTokenLifetime - TimeSpan.FromMinutes(1);
                await scope.ServiceProvider.GetRequiredService<IConnectionRepository>().MarkUsedAsync(connectionId, lapsed, session);
                await session.CommitAsync();
            }

            List<ConnectedApp> listed = await ConnectedAppsAsync(_host.MemberClient);

            Assert.Empty(listed);
        }

        [Fact]
        public async Task Refresh_RecordsWhenTheConnectionLastGotTokens()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.Read);
            DateTimeOffset redeemed = Assert.Single(await ConnectedAppsAsync(_host.MemberClient)).LastUsedAt;
            DateTimeOffset refreshing = DateTimeOffset.UtcNow;

            await _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!);

            DateTimeOffset refreshed = Assert.Single(await ConnectedAppsAsync(_host.MemberClient)).LastUsedAt;
            Assert.True(refreshed >= refreshing, $"Last used {refreshed:O}, before the refresh began at {refreshing:O}.");
            Assert.True(refreshed > redeemed, $"Last used {refreshed:O}, not after the redemption's {redeemed:O}.");
        }

        [Fact]
        public async Task Approve_ShelfTheUserDoesNotReach_IsRefused()
        {
            OAuthTestFlowException refused = await ApproveRefusedAsync(TokenOf(_host.MemberClient), Approval((_other.Id, ShelfPermission.Read)));

            Assert.Equal(
                (HttpStatusCode.Forbidden, "You can no longer reach one of the shelves you picked. Load the page again and pick again."),
                (refused.StatusCode, refused.ErrorDescription));
            Assert.Empty(await ConnectedAppsAsync(_host.MemberClient));
        }

        [Fact]
        public async Task Approve_NoShelf_IsRefused()
        {
            OAuthTestFlowException refused = await ApproveRefusedAsync(TokenOf(_host.MemberClient), new { shelves = Array.Empty<object>() });

            Assert.Equal((HttpStatusCode.Forbidden, "Pick at least one shelf for the app to reach."), (refused.StatusCode, refused.ErrorDescription));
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
            Assert.Single(await ConnectedAppsAsync(_host.MemberClient));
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
            Assert.Empty(await ConnectedAppsAsync(_host.MemberClient));
            // The client is gone with its last token, so the refresh is refused for the client before its token is read.
            Assert.Equal("invalid_client", refresh.Error);
        }

        [Fact]
        public async Task Sweep_ApprovalNeverRedeemed_DeletesItsConnection()
        {
            (OAuthTestAuthorization authorization, _) = await ApproveMemberAsync();
            Connection? approved = await ConnectionOfAsync(authorization);
            DateTime whileItsCodeLasts = DateTime.UtcNow + (ConnectionAuthorizationServer.AuthorizationCodeLifetime / 2);
            DateTime afterItsCodeExpires = DateTime.UtcNow + ConnectionAuthorizationServer.AuthorizationCodeLifetime + TimeSpan.FromSeconds(10);
            DateTime noClientOldEnough = DateTime.UtcNow.AddDays(-1);

            await SweepAsync(whileItsCodeLasts, clientsRegisteredBefore: noClientOldEnough);
            Connection? kept = await ConnectionOfAsync(authorization);
            await SweepAsync(afterItsCodeExpires, clientsRegisteredBefore: noClientOldEnough);

            Assert.NotNull(approved);
            Assert.NotNull(kept);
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
            (OAuthTestAuthorization authorization, string code) = await ApproveMemberAsync();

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
        // since the library's consent endpoints are outside the API description; this holds them to the names it
        // reads.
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
        }

        // A request answered, or one never made, is not found: the consent page tells the user to start again from the app.
        [Fact]
        public async Task ConsentPage_RequestAnsweredOrNeverMade_IsNotFound()
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);
            string request = $"/oauth/authorize/requests/{Uri.EscapeDataString(authorization.RequestId)}";
            using HttpResponseMessage denied = await _host.MemberClient.PostAsync($"{request}/deny", null);

            using HttpResponseMessage askedAgain = await _host.MemberClient.GetAsync(request);
            using HttpResponseMessage approvedAfter = await _host.MemberClient.PostAsJsonAsync($"{request}/approve", Approval((_docs.Id, ShelfPermission.Read)));
            using HttpResponseMessage unknown = await _host.MemberClient.GetAsync("/oauth/authorize/requests/no-such-request");

            Assert.Equal(HttpStatusCode.OK, denied.StatusCode);
            Assert.Equal(
                (HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound),
                (askedAgain.StatusCode, approvedAfter.StatusCode, unknown.StatusCode));
            Assert.Empty(await ConnectedAppsAsync(_host.MemberClient));
        }

        [Fact]
        public async Task Approve_SameRequestAgain_IsRefusedAndKeepsOneConnection()
        {
            (OAuthTestAuthorization authorization, string code) = await ApproveMemberAsync();

            await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.ApproveAsync(authorization, TokenOf(_host.MemberClient), Approval((_docs.Id, ShelfPermission.ReadWrite))));
            await _oauth.RedeemCodeAsync(authorization, code);

            ConnectedAppShelf shelf = Assert.Single(Assert.Single(await ConnectedAppsAsync(_host.MemberClient)).Shelves);
            Assert.Equal(ShelfPermission.Read, shelf.Permission);
        }

        // The library refuses a request it has completed (above), but two approvals of one request at once both
        // reach the grant handler; these ask it as the second would be asked.
        [Fact]
        public async Task Approve_SameRequestByTheSameUserAtOnce_NamesTheFirstConnection()
        {
            (OAuthTestAuthorization authorization, _) = await ApproveMemberAsync();
            Connection first = (await ConnectionOfAsync(authorization))!;

            OAuthApprovalDecision second = await ApproveDirectlyAsync(authorization, _host.MemberId);

            Assert.False(second.IsRefused);
            Assert.Equal(first.Id.ToString(), second.Grant!.GrantId);
            Assert.Equal(ShelfPermission.Read, Assert.Single((await ConnectionOfAsync(authorization))!.Shelves).Permission);
        }

        [Fact]
        public async Task Approve_SameRequestByAnotherUserAtOnce_IsRefusedAndKeepsTheFirst()
        {
            (OAuthTestAuthorization authorization, _) = await ApproveMemberAsync();
            Guid adminId = (await _host.AdminClient.GetFromJsonAsync<JsonElement>("/api/users/me")).GetProperty("id").GetGuid();

            OAuthApprovalDecision second = await ApproveDirectlyAsync(authorization, adminId);

            Assert.True(second.IsRefused);
            Assert.Equal("Someone else approved this request.", second.RefusalDetail);
            Assert.Equal(_host.MemberId, (await ConnectionOfAsync(authorization))?.UserId);
        }

        [Fact]
        public async Task ConnectionToken_ClaimsNotTheConnections_FindNoCaller()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.Read);
            Guid connectionId = await OnlyConnectionIdAsync(_host.MemberClient);
            using IServiceScope scope = _host.Services.CreateScope();
            ShelfCallers callers = scope.ServiceProvider.GetRequiredService<ShelfCallers>();
            string member = _host.MemberId.ToString();

            ConnectionCaller? its = await callers.ForConnectionTokenAsync(connectionId.ToString(), member, connected.Client.ClientId);
            ConnectionCaller? anotherSubject = await callers.ForConnectionTokenAsync(connectionId.ToString(), Guid.NewGuid().ToString(), connected.Client.ClientId);
            ConnectionCaller? anotherClient = await callers.ForConnectionTokenAsync(connectionId.ToString(), member, "https://another.example/client.json");

            Assert.Equal(connectionId, its?.Connection.Id);
            Assert.Null(anotherSubject);
            Assert.Null(anotherClient);
        }

        [Fact]
        public async Task Approve_RequestAnotherUserApproved_IsRefused()
        {
            (OAuthTestAuthorization authorization, _) = await ApproveMemberAsync();

            OAuthTestFlowException refused = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.ApproveAsync(authorization, TokenOf(_host.AdminClient), Approval((_docs.Id, ShelfPermission.ReadWrite))));

            // The library knows the request is completed and refuses before asking the grant handler, whose own
            // refusal of another user's approval covers the two approving at once.
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.Equal(_host.MemberId, (await ConnectionOfAsync(authorization))?.UserId);
        }

        [Fact]
        public async Task Connect_PasswordChanged_RefusesItsTokenAndItsRefreshAndIsNotListed()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);

            (await _host.MemberClient.PutAsJsonAsync("/api/users/me/password", new { currentPassword = ServerTestHost.Password, newPassword = NewPassword }))
                .EnsureSuccessStatusCode();
            HttpResponseMessage response = await client.GetAsync("/api/shelves");
            OAuthTestFlowException refresh = await Assert.ThrowsAsync<OAuthTestFlowException>(
                () => _oauth.RefreshAsync(connected.Client, connected.Tokens.RefreshToken!));

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("invalid_grant", refresh.Error);
            Assert.Empty(await ConnectedAppsAsync(_host.MemberClient));
        }

        // A password set without the current one, as a reset link does, ends every session, and so every
        // connection.
        [Fact]
        public async Task Connect_PasswordSetForTheUser_RefusesItsToken()
        {
            Connected connected = await ConnectMemberAsync(ShelfPermission.ReadWrite);
            using HttpClient client = _host.CreateClient(connected.Tokens.AccessToken);

            using (IServiceScope scope = _host.Services.CreateScope())
            {
                Assert.True(await scope.ServiceProvider.GetRequiredService<IPasswordResetService>().SetPasswordAsync(_host.MemberId, NewPassword));
            }

            HttpResponseMessage response = await client.GetAsync("/api/shelves");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // An access token outlives the password change made from its session until it expires; it cannot
        // approve an app that would outlive the change.
        [Fact]
        public async Task Approve_FromAnAccessTokenOlderThanThePassword_IsRefused()
        {
            (await _host.MemberClient.PutAsJsonAsync("/api/users/me/password", new { currentPassword = ServerTestHost.Password, newPassword = NewPassword }))
                .EnsureSuccessStatusCode();

            OAuthTestFlowException refused = await ApproveRefusedAsync(TokenOf(_host.MemberClient), Approval((_docs.Id, ShelfPermission.Read)));

            Assert.Equal((HttpStatusCode.Forbidden, "Your password has changed since you signed in. Sign in again."), (refused.StatusCode, refused.ErrorDescription));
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

            Assert.Contains("through a connection its user", instructions, StringComparison.Ordinal);
            Assert.DoesNotContain("BYTESHELF_KEY", instructions, StringComparison.Ordinal);
            Assert.DoesNotContain("Authorization", instructions, StringComparison.Ordinal);
            Assert.Contains("create_upload_link", instructions, StringComparison.Ordinal);
        }

        /// <summary>
        /// Asks the grant handler, as the library would, to approve <paramref name="authorization"/>'s request as
        /// <paramref name="userId"/>, signed in with their current password, for reading and writing docs.
        /// </summary>
        private async Task<OAuthApprovalDecision> ApproveDirectlyAsync(OAuthTestAuthorization authorization, Guid userId)
        {
            using IServiceScope scope = _host.Services.CreateScope();
            UserCredentials credentials = (await scope.ServiceProvider.GetRequiredService<IUserLoginRepository>().GetCredentialsByUserIdAsync(userId))!;
            ClaimsIdentity identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(CredentialStamp.ClaimType, CredentialStamp.Of(credentials.PasswordHash))],
                authenticationType: "test");
            return await scope.ServiceProvider.GetRequiredService<IOAuthGrantHandler>().ApproveAsync(
                new OAuthApprovalContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) },
                    RequestId = authorization.RequestId,
                    Client = new OAuthClientInfo { ClientId = authorization.Client.ClientId, RegistrationKind = OAuthClientRegistrationKind.Registered, ClientName = ClientName },
                    RedirectUri = RedirectUri,
                    RequestedScopes = [],
                    ApprovalBody = JsonSerializer.SerializeToElement(Approval((_docs.Id, ShelfPermission.ReadWrite))),
                },
                CancellationToken.None);
        }

        /// <summary>A new app's authorization, approved by the member to read docs, and its code, not yet redeemed.</summary>
        private async Task<(OAuthTestAuthorization Authorization, string Code)> ApproveMemberAsync()
        {
            OAuthTestRegisteredClient client = await _oauth.RegisterAsync(RedirectUri, clientName: ClientName);
            OAuthTestAuthorization authorization = await _oauth.AuthorizeAsync(client, Resource);
            return (authorization, await _oauth.ApproveAsync(authorization, TokenOf(_host.MemberClient), Approval((_docs.Id, ShelfPermission.Read))));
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
