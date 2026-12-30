using System.Globalization;
using ByteShelf.Plugins;
using ByteShelfCommon;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.Plugin
{
    /// <summary>
    /// Registers <see cref="PluginGreeting"/> and, for every line of <see cref="ReadersFileName"/> in its folder,
    /// <see cref="WordsReader"/> of the version and for the media types it names
    /// (TestPlugins.AddReadingServerPlugin), and for every line of <see cref="MakersFileName"/> <see cref="WordsMaker"/>
    /// of thumbnails so (TestPlugins.AddMakingServerPlugin), then throws if its folder holds <see cref="FailingFileName"/>
    /// (TestPlugins.AddFailingServerPlugin), or if <see cref="NeededFileName"/> in it names a service that
    /// was not registered before it; one that was, a service of its own takes (TestPlugins.AddServerPluginNeeding). The service <see cref="ReplacedFileName"/> names it
    /// registers itself (TestPlugins.AddServerPluginReplacing).
    /// </summary>
    public sealed class TestPlugin : IByteShelfPlugin
    {
        private const string FailingFileName = "fail-registration";

        private const string NeededFileName = "needed-service";

        private const string ReplacedFileName = "replaced-service";

        private const string ReadersFileName = "readers";

        private const string MakersFileName = "makers";

        public void Configure(IPluginBuilder builder)
        {
            IServiceCollection services = builder.Services;
            services.AddSingleton(new PluginGreeting(typeof(ShelfPath).Assembly.Location));

            string folder = Path.GetDirectoryName(typeof(TestPlugin).Assembly.Location)!;
            string needed = Path.Combine(folder, NeededFileName);
            if (File.Exists(needed))
            {
                ServiceDescriptor found = services.FirstOrDefault(descriptor => descriptor.ServiceType.FullName == File.ReadAllText(needed))
                    ?? throw new InvalidOperationException($"There is no {File.ReadAllText(needed)}.");
                services.AddScoped(typeof(Taking<>).MakeGenericType(found.ServiceType));
            }

            string replaced = Path.Combine(folder, ReplacedFileName);
            if (File.Exists(replaced))
            {
                Type service = services.First(descriptor => descriptor.ServiceType.FullName == File.ReadAllText(replaced)).ServiceType;
                services.AddScoped(service, _ => throw new InvalidOperationException("Never made."));
            }

            string readers = Path.Combine(folder, ReadersFileName);
            foreach (string line in File.Exists(readers) ? File.ReadAllLines(readers) : [])
            {
                string[] words = line.Split(' ');
                builder.AddReader<WordsReader>(int.Parse(words[0], CultureInfo.InvariantCulture), words[1..]);
            }

            string makers = Path.Combine(folder, MakersFileName);
            foreach (string line in File.Exists(makers) ? File.ReadAllLines(makers) : [])
            {
                string[] words = line.Split(' ');
                builder.AddMaker<WordsMaker>(new DerivedFileDeclaration(DerivedKind.Thumbnail, int.Parse(words[0], CultureInfo.InvariantCulture), words[1..]));
            }

            // As a plugin that calls out would; it adds to registrations the server has made already.
            services.AddHttpClient("test-plugin");

            // Its controllers again, as a plugin may; the server adds them itself.
            services.AddControllers().AddApplicationPart(typeof(TestPlugin).Assembly);

            if (File.Exists(Path.Combine(folder, FailingFileName)))
            {
                throw new InvalidOperationException("It was told to fail.");
            }
        }
    }
}
