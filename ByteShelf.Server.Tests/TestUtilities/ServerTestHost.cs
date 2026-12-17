using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ByteShelf.Server.Mcp;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Users.Services;
using ByteShelfCommon;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ByteShelf.Server.Tests.TestUtilities
{
    /// <summary>
    /// The whole server, built by <see cref="Program.BuildApplication"/> on a root of the test's own and
    /// served in memory, with an admin signed in on <see cref="AdminClient"/> and a user without roles
    /// or shelf access on <see cref="MemberClient"/>.
    /// </summary>
    public sealed class ServerTestHost : IAsyncDisposable
    {
        public const string AdminEmail = "admin@byteshelf.test";
        public const string MemberEmail = "member@byteshelf.test";
        public const string MemberName = "Member";
        public const string Password = "password-for-tests";

        /// <summary>A public address for a host that makes passkeys: the in-memory server's own, a loopback origin browsers accept over http.</summary>
        public const string PasskeyAddress = SoftwareAuthenticator.Origin + "/";

        private readonly WebApplication _app;

        private ServerTestHost(WebApplication app, TestRoot root)
        {
            _app = app;
            TestRoot = root;
            AnonymousClient = app.GetTestClient();
            AdminClient = app.GetTestClient();
            MemberClient = app.GetTestClient();
        }

        public TestRoot TestRoot { get; }

        public IServiceProvider Services => _app.Services;

        public HttpClient AnonymousClient { get; }

        public HttpClient AdminClient { get; }

        public HttpClient MemberClient { get; }

        public Guid MemberId { get; private set; }

        /// <summary>A client of the in-memory server without credentials of its own, for ByteShelfClient to drive.</summary>
        public HttpClient CreateClient()
        {
            return _app.GetTestClient();
        }

        /// <summary>A client of the in-memory server sending <paramref name="bearer"/>, an access token or a shelf key, as <c>Authorization: Bearer</c>.</summary>
        public HttpClient CreateClient(string bearer)
        {
            HttpClient client = _app.GetTestClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            return client;
        }

        /// <summary>A handler sending requests to the in-memory server at <c>http://localhost/</c>, for code that makes its own clients.</summary>
        public HttpMessageHandler CreateHandler()
        {
            return _app.GetTestServer().CreateHandler();
        }

        /// <summary>The in-memory server's answer to a GET of <paramref name="path"/> exactly as it is written, its percent-encoding decoded as Kestrel does.</summary>
        public Task<HttpContext> SendRawAsync(string path)
        {
            return _app.GetTestServer().SendAsync(context =>
            {
                context.Request.Method = HttpMethods.Get;
                context.Request.Path = PathString.FromUriComponent(path);
            });
        }

        /// <summary>Creates a shelf as the admin and answers it.</summary>
        public async Task<ShelfInfo> CreateShelfAsync(string name)
        {
            HttpResponseMessage response = await AdminClient.PostAsJsonAsync("/api/shelves", new CreateShelfRequest { Name = name });
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ShelfInfo>())!;
        }

        /// <summary>A share code of the right shape that names no link.</summary>
        public const string NoSuchShareCode = "NoSuchLink00";

        /// <summary>
        /// Makes a share link to <paramref name="path"/> on <paramref name="shelf"/> as the admin, opening as
        /// <paramref name="opens"/> (<c>page</c> or <c>file</c>) when given, and answers it.
        /// </summary>
        public async Task<ShareLink> ShareAsAdminAsync(string shelf, string path, string? opens = null)
        {
            string query = $"path={Uri.EscapeDataString(path)}" + (opens == null ? string.Empty : $"&opens={opens}");
            HttpResponseMessage response = await AdminClient.PostAsync($"/api/shelves/{shelf}/share-link?{query}", null);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ShareLink>())!;
        }

        /// <summary>The code a link's URL ends in, of a share link or an upload link alike.</summary>
        public static string SecretOf(string url)
        {
            return url[(url.LastIndexOf('/') + 1)..];
        }

        /// <summary>Stores <paramref name="contents"/> on <paramref name="shelf"/> as the admin, typed <paramref name="contentType"/>, and answers the file.</summary>
        public async Task<ShelfFile> PutAsAdminAsync(string shelf, string path, byte[] contents, string contentType)
        {
            using ByteArrayContent body = new ByteArrayContent(contents) { Headers = { ContentType = new MediaTypeHeaderValue(contentType) } };
            HttpResponseMessage response = await AdminClient.PutAsync($"/api/shelves/{shelf}/content?path={Uri.EscapeDataString(path)}", body);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ShelfFile>())!;
        }

        /// <summary>Creates a key to <paramref name="shelf"/> as the admin, and answers it with its secret.</summary>
        public async Task<CreatedShelfKey> CreateKeyAsync(string shelf, ShelfPermission permission)
        {
            HttpResponseMessage response = await AdminClient.PostAsJsonAsync(
                $"/api/shelves/{shelf}/keys", new CreateShelfKeyRequest { Name = "test program", Permission = permission });
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<CreatedShelfKey>())!;
        }

        /// <summary>A client sending a new key to <paramref name="shelf"/> with <paramref name="permission"/>.</summary>
        public async Task<HttpClient> CreateKeyClientAsync(string shelf, ShelfPermission permission)
        {
            return CreateKeyClient((await CreateKeyAsync(shelf, permission)).Secret);
        }

        /// <summary>Grants the member <paramref name="permission"/> on <paramref name="shelf"/>, or changes it, as the admin.</summary>
        public async Task GrantMemberAsync(string shelf, ShelfAccessPermission permission)
        {
            HttpResponseMessage response = await AdminClient.PutAsJsonAsync(
                $"/api/shelves/{shelf}/access/{MemberId}", new SetShelfAccessRequest { Permission = permission });
            response.EnsureSuccessStatusCode();
        }

        /// <summary>A client sending <paramref name="secret"/> as its shelf key on every request.</summary>
        public HttpClient CreateKeyClient(string secret)
        {
            HttpClient client = _app.GetTestClient();
            client.DefaultRequestHeaders.Add(ShelfKeys.HeaderName, secret);
            return client;
        }

        /// <param name="configureServices">Runs once the server's own services are registered, such as to route its calls to another host or replace a service.</param>
        /// <param name="pluginsPath">The folder of plugins to load; none when null.</param>
        /// <param name="webRootPath">The folder the web UI is published in; none when null, as without a built web UI.</param>
        /// <param name="appBaseUrl">The server's configured public address, as <c>APP_BASE_URL</c> sets it; none when null.</param>
        public static async Task<ServerTestHost> StartAsync(Action<IServiceCollection>? configureServices = null, string? pluginsPath = null, string? webRootPath = null, string? appBaseUrl = null)
        {
            TestRoot root = TestRoot.Create();

            // Development, which checks the registrations as the container is built.
            string[] args = webRootPath == null ? ["--environment", "Development"] : ["--environment", "Development", "--webroot", webRootPath];
            WebApplication app = Program.BuildApplication(
                Program.CreateBuilder(args),
                ServerSettings.Open(root.Root) with { PluginsPath = pluginsPath, PublicAddress = new PublicAddress(appBaseUrl) },
                builder =>
                {
                    builder.WebHost.UseTestServer();
                    builder.Logging.SetMinimumLevel(LogLevel.Warning);

                    // The MCP tools call the server's own API; in memory, the in-memory server is that.
                    builder.Services.AddHttpClient(SelfApi.HttpClientName, client => client.BaseAddress = new Uri("http://localhost/"))
                        .ConfigurePrimaryHttpMessageHandler(services => ((TestServer)services.GetRequiredService<IServer>()).CreateHandler());

                    // The program plugins' processes are of, which the tests' own is not.
                    builder.Services.AddSingleton(TestDerivedPlugins.ServerExecutable);
                    configureServices?.Invoke(builder.Services);
                });

            await app.StartAsync();
            ServerTestHost host = new ServerTestHost(app, root);

            using (IServiceScope scope = app.Services.CreateScope())
            {
                IUserService users = scope.ServiceProvider.GetRequiredService<IUserService>();
                await users.CreateUserAsync(AdminEmail, "Admin", Password, new[] { UserRoles.Admin });
                host.MemberId = (await users.CreateUserAsync(MemberEmail, MemberName, Password)).Id;
            }

            await host.SignInAsync(host.AdminClient, AdminEmail);
            await host.SignInAsync(host.MemberClient, MemberEmail);
            return host;
        }

        /// <summary>A host with <see cref="PasskeyAddress"/> as its public address, so passkeys are on.</summary>
        public static Task<ServerTestHost> StartWithPasskeysAsync(Action<IServiceCollection>? configureServices = null)
        {
            return StartAsync(services =>
            {
                services.AddSingleton(new PublicAddress(PasskeyAddress));
                configureServices?.Invoke(services);
            });
        }

        /// <summary>Stops the server, leaving its root in place until the host is disposed, for work on a root no server runs on.</summary>
        public async Task StopAsync()
        {
            await _app.StopAsync();
        }

        public async ValueTask DisposeAsync()
        {
            AnonymousClient.Dispose();
            AdminClient.Dispose();
            MemberClient.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
            await TestRoot.DisposeAsync();
        }

        /// <summary>A new client signed in as <paramref name="email"/> with <paramref name="password"/>, <see cref="Password"/> unless given.</summary>
        public async Task<HttpClient> CreateSignedInClientAsync(string email, string password = Password)
        {
            HttpClient client = _app.GetTestClient();
            await SignInAsync(client, email, password);
            return client;
        }

        /// <summary>The server's answer to signing in as <paramref name="email"/> with <paramref name="password"/>, whatever it is.</summary>
        public Task<HttpResponseMessage> TrySignInAsync(string email, string password)
        {
            return AnonymousClient.PostAsJsonAsync("/api/auth/login", new { username = email, password });
        }

        private async Task SignInAsync(HttpClient client, string email, string password = Password)
        {
            HttpResponseMessage login = await TrySignInAsync(email, password);
            login.EnsureSuccessStatusCode();
            using JsonDocument body = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.RootElement.GetProperty("token").GetString());
        }
    }
}
