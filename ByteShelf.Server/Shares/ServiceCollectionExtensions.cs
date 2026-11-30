using ByteShelf.Server.Shares.Services;

namespace ByteShelf.Server.Shares
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>Share links and what they reach, for <c>/s/{code}</c> and the share page's reads.</summary>
        public static IServiceCollection AddShareServices(this IServiceCollection services)
        {
            services.AddScoped<ShareLinks>();
            services.AddScoped<SharedEntries>();
            return services;
        }
    }
}
