using ByteShelf.Server.Links;
using ByteShelf.Server.Shares.Services;

namespace ByteShelf.Server.Shares
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>Share links and what they reach, for <c>/s/{code}</c> and the share page's reads.</summary>
        public static IServiceCollection AddShareServices(this IServiceCollection services)
        {
            services.AddLinkKind<ShareLinks>();
            services.AddScoped<SharedEntries>();
            return services;
        }
    }
}
