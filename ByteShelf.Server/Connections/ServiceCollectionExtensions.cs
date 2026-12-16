using ByteShelf.Server.Access.Auth;
using ByteShelf.Server.Connections.Repositories;
using ByteShelf.Server.Connections.Services;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Shared.RateLimiting;
using EasyReasy.Auth;
using Microsoft.AspNetCore.Authentication;

namespace ByteShelf.Server.Connections
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// The authorization server an MCP client signs in through to become a user's connection
        /// (<see cref="ConnectionAuthorizationServer"/>): its rows in SQLite and its decisions in
        /// <see cref="ConnectionGrantHandler"/>, and the program scheme told to accept a connection's token. The
        /// library sweeps the rows past use itself, through the store. Where the public address cannot be an
        /// OAuth issuer (<see cref="ConnectionsAvailability"/>) none of it is registered; the user's list of
        /// connected apps is, so connections made before the address changed can still be seen and ended.
        /// </summary>
        public static IServiceCollection AddConnectionServices(this IServiceCollection services, PublicAddress publicAddress)
        {
            OAuthServerOptions options = ConnectionAuthorizationServer.OptionsFor(publicAddress);
            ConnectionsAvailability availability = new ConnectionsAvailability(RefusalOf(options));
            services.AddSingleton(availability);
            services.AddScoped<ConnectionService>();
            if (!availability.IsOn)
            {
                return services;
            }

            services.AddEasyReasyOAuthServer<OAuthServerStore, ConnectionGrantHandler>(options);
            services.Configure<ProgramCallerAuthenticationOptions>(ProgramCallerAuthentication.Scheme, scheme => scheme.AcceptsConnections = true);
            return services;
        }

        /// <summary>
        /// Maps the authorization server's endpoints: discovery, registration, authorization, the consent page's
        /// three request endpoints, token and revocation. Registering a client and starting an authorization,
        /// which anyone may call, are held to the strict tier. First checks that the program scheme can reach the
        /// library's connection scheme, so the start fails rather than every connection. Where connecting is off,
        /// says why instead.
        /// </summary>
        public static void MapConnectionAuthorizationServer(this WebApplication app)
        {
            ConnectionsAvailability availability = app.Services.GetRequiredService<ConnectionsAvailability>();
            if (!availability.IsOn)
            {
                app.Logger.LogWarning("Connecting MCP clients through OAuth is off: APP_BASE_URL cannot be an OAuth issuer. {Reason}", availability.OffReason);
                return;
            }

            ProgramCallerAuthenticationHandler.EnsureConnectionSchemeAsync(app.Services.GetRequiredService<IAuthenticationSchemeProvider>()).GetAwaiter().GetResult();
            OAuthServerEndpoints endpoints = app.AddOAuthServerEndpoints();
            endpoints.Registration?.RequireRateLimiting(RateLimitPolicies.Strict);
            endpoints.Authorization.RequireRateLimiting(RateLimitPolicies.Strict);
        }

        // The library's own check of its options, on a registration thrown away: it is the rule for what an issuer
        // may be, so it is asked rather than copied. This is replaced by the library's public validation of the
        // options, answering their problems, a library change that ships on its own and is not made from this
        // repository.
        private static string? RefusalOf(OAuthServerOptions options)
        {
            try
            {
                new ServiceCollection().AddEasyReasyOAuthServer<OAuthServerStore, ConnectionGrantHandler>(options);
                return null;
            }
            catch (ArgumentException exception)
            {
                return exception.Message;
            }
        }
    }
}
