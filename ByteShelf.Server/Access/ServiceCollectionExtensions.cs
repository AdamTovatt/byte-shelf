using ByteShelf.Server.Access.Auth;
using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Access.Services;
using EasyReasy.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace ByteShelf.Server.Access
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>Shelf grants, shelf keys, connections, the program scheme and the policy shelf endpoints require.</summary>
        public static IServiceCollection AddAccessServices(this IServiceCollection services)
        {
            services.AddScoped<IShelfGrantRepository, ShelfGrantRepository>();
            services.AddScoped<IShelfKeyRepository, ShelfKeyRepository>();
            services.AddScoped<IShelfKeyGrantRepository, ShelfKeyGrantRepository>();
            services.AddScoped<IConnectionRepository, ConnectionRepository>();
            services.AddScoped<ICallerOwnedRows>(provider => provider.GetRequiredService<IShelfGrantRepository>());
            services.AddScoped<ICallerOwnedRows>(provider => provider.GetRequiredService<IShelfKeyGrantRepository>());
            services.AddScoped<CallerOwnedTables>();
            services.AddScoped<IShelfGrantService, ShelfGrantService>();
            services.AddScoped<IShelfKeyService, ShelfKeyService>();
            services.AddScoped<IShelfAccessResolver, ShelfAccessResolver>();
            services.AddScoped<ShelfCallers>();
            services.AddScoped<ShelfKeyRemoval>();

            services.AddAuthentication()
                .AddScheme<ProgramCallerAuthenticationOptions, ProgramCallerAuthenticationHandler>(ProgramCallerAuthentication.Scheme, configureOptions: null);

            // A key or a connection's token sent as the bearer token is the program scheme's, and a user's
            // session is never one: the session scheme refuses either outright, rather than fail to read it
            // as a token on every such request and log that it did. Configure, not PostConfigure: see
            // AuthSetup.Configure.
            services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                JwtBearerEvents events = options.Events ?? new JwtBearerEvents();
                Func<MessageReceivedContext, Task> earlier = events.OnMessageReceived;
                events.OnMessageReceived = context =>
                {
                    if (ProgramCallerAuthenticationHandler.SendsProgramBearer(
                        context.HttpContext, context.HttpContext.RequestServices.GetRequiredService<IOAuthConnectionTokenCheck>()))
                    {
                        context.NoResult();
                        return Task.CompletedTask;
                    }

                    return earlier(context);
                };
                options.Events = events;
            });

            services.AddAuthorization(options =>
            {
                options.AddPolicy(ProgramCallerAuthentication.ShelfCallerPolicy, policy => policy
                    .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme, ProgramCallerAuthentication.Scheme)
                    .RequireAuthenticatedUser());
            });

            return services;
        }
    }
}
