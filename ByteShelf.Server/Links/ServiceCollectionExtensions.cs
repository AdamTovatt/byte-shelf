using ByteShelf.Server.Links.Repositories;
using ByteShelf.Server.Links.Services;
using ByteShelf.Server.Shared;

namespace ByteShelf.Server.Links
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// What every kind of link shares: the <c>shelf_link</c> table, the maker's access each use checks, and the
        /// shelf's list of links. Each kind registers itself as an <see cref="ILinkKind"/> with <see cref="AddLinkKind{TStore}"/>.
        /// </summary>
        public static IServiceCollection AddLinkServices(this IServiceCollection services)
        {
            services.TryAddTimeProvider();
            services.AddScoped<ILinkRepository, LinkRepository>();
            services.AddScoped<ILinkService, LinkService>();
            return services;
        }

        /// <summary>A kind of link: its store, and the same store as one of the kinds the shelf's list of links knows.</summary>
        public static IServiceCollection AddLinkKind<TStore>(this IServiceCollection services)
            where TStore : class, ILinkKind
        {
            services.AddScoped<TStore>();
            services.AddScoped<ILinkKind>(provider => provider.GetRequiredService<TStore>());
            return services;
        }
    }
}
