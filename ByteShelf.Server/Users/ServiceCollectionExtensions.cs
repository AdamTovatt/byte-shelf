using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Replication;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Shared.Auth;
using ByteShelf.Server.Users.Models;
using ByteShelf.Server.Users.Repositories;
using ByteShelf.Server.Users.Services;
using EasyReasy.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace ByteShelf.Server.Users
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// The first admin, created at the server's start from <paramref name="settings"/> while there are
        /// no users (<see cref="InitialAccountSeeder"/>): the web host's, so the server's commands and the
        /// service tests never read <c>INITIAL_ADMIN_*</c>.
        /// </summary>
        public static IServiceCollection AddInitialAdmin(this IServiceCollection services, InitialAdminSettings settings)
        {
            // The seeder asks whether this server is a replica, which makes no first admin.
            services.AddReplicationState();
            services.AddSingleton(settings);
            services.AddHostedService<InitialAccountSeeder>();
            return services;
        }

        /// <param name="services">The service collection.</param>
        /// <param name="jwtSecret">What sessions are signed with.</param>
        /// <remarks>Reset links are made on the registered <see cref="PublicAddress"/>.</remarks>
        public static IServiceCollection AddUserServices(this IServiceCollection services, string jwtSecret)
        {
            services.TryAddTimeProvider();

            services.AddEasyReasyAuth(jwtSecret, AuthSetup.Configure);

            // Every request of a signed-in user sees the roles they have now, not the token's. Configure,
            // not PostConfigure: see AuthSetup.Configure.
            services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Events ??= new JwtBearerEvents();
                CurrentUserTokenValidation.AddTo(options.Events);
            });

            services.AddSingleton<IPasswordHasher, SecurePasswordHasher>();
            services.AddPasswordResetTokenHandler();

            // Library defaults on purpose: 30-day refresh tokens, 1-hour access tokens, and one token
            // family per device, so a user can be signed in on several at once.
            services.AddRefreshTokenService<RefreshTokenStore>();
            services.AddScoped<IRefreshClaimsResolver, CurrentRolesRefreshResolver>();
            services.AddScoped<IExpiredRefreshTokenCleanup>(provider =>
                (IExpiredRefreshTokenCleanup)provider.GetRequiredService<IRefreshTokenStore>());
            services.AddScoped<ISessionStampStore>(provider =>
                (ISessionStampStore)provider.GetRequiredService<IRefreshTokenStore>());

            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<IUserLoginRepository, UserLoginRepository>();
            services.AddScoped<IPasskeyRepository, PasskeyRepository>();
            services.AddScoped<ICallerOwnedRows>(provider => provider.GetRequiredService<IUserLoginRepository>());
            services.AddScoped<ICallerOwnedRows>(provider => provider.GetRequiredService<IPasskeyRepository>());
            services.AddScoped<IPasswordResetTokenRepository, PasswordResetTokenRepository>();

            services.AddScoped<IUserService, UserService>();
            services.AddScoped<SessionIssuer>();
            services.AddScoped<IAuthRequestValidationService, AuthRequestValidationService>();

            // Built on first use from the registered public address, which a test may replace.
            services.AddSingleton(provider => PasskeyRelyingParty.For(
                provider.GetRequiredService<PublicAddress>(),
                provider.GetRequiredService<ILogger<PasskeyRelyingParty>>()));
            services.AddSingleton<PasskeyChallenges>();
            services.AddScoped<PasskeyService>();

            // Passkeys are listed as not to be added on a replica, which refuses writes.
            services.AddReplicationState();
            services.AddScoped<IPasswordResetService, PasswordResetService>();
            services.AddScoped<IPasswordResetNotifier, EmailPasswordResetNotifier>();

            services.AddSingleton<ResetLinkOutbox>();
            services.AddHostedService<ResetLinkSender>();
            services.AddHostedService<ExpiredTokenCleanupWorker>();

            return services;
        }
    }
}
