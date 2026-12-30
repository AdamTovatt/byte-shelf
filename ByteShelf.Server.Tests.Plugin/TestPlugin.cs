using System.Globalization;
using ByteShelf.Plugins;
using ByteShelfCommon;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.Plugin
{
    /// <summary>
    /// Registers <see cref="PluginGreeting"/>, an HTTP client and its controllers. Files in its folder have it do more, or fail:
    /// <c>TestPlugins</c>, in the tests, writes them.
    /// </summary>
    public sealed class TestPlugin : IByteShelfPlugin
    {
        /// <summary>There, the registration throws at its end (<c>AddFailingServerPlugin</c>).</summary>
        private const string FailingFileName = "fail-registration";

        /// <summary>There, it adds <see cref="FailingHostedService"/> (<c>AddServerPluginWithAFailingHostedService</c>).</summary>
        private const string FailingHostedServiceFileName = "fail-hosted-service";

        /// <summary>Names a service that a service of its own takes; the registration throws when that is not registered before it (<c>AddServerPluginNeeding</c>).</summary>
        private const string NeededFileName = "needed-service";

        /// <summary>Names a service of the server's that it registers one of its own as (<c>AddServerPluginReplacing</c>).</summary>
        private const string ReplacedFileName = "replaced-service";

        /// <summary>A line for each <see cref="WordsReader"/> it adds: the version and the media types (<c>AddReadingServerPlugin</c>).</summary>
        private const string ReadersFileName = "readers";

        /// <summary>A line for each <see cref="WordsMaker"/> of thumbnails it adds: the version and the media types (<c>AddMakingServerPlugin</c>).</summary>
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

            if (File.Exists(Path.Combine(folder, FailingHostedServiceFileName)))
            {
                services.AddHostedService<FailingHostedService>();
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
