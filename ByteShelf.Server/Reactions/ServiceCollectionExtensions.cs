using ByteShelf.Server.Access.Repositories;
using ByteShelf.Server.Reactions.Repositories;
using ByteShelf.Server.Reactions.Services;
using ByteShelf.Server.Shared;
using ByteShelf.Server.Storage.Repositories;

namespace ByteShelf.Server.Reactions
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>Reactions to files: the <c>file_reaction</c> table, one of the tables a file owns, and giving and listing them.</summary>
        public static IServiceCollection AddReactionServices(this IServiceCollection services)
        {
            services.TryAddTimeProvider();
            services.AddScoped<IFileReactionRepository, FileReactionRepository>();
            services.AddScoped<IFileOwnedRows>(provider => provider.GetRequiredService<IFileReactionRepository>());
            services.AddScoped<ICallerOwnedRows>(provider => provider.GetRequiredService<IFileReactionRepository>());
            services.AddScoped<FileReactionService>();
            return services;
        }
    }
}
