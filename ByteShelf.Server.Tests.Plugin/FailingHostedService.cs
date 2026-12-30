using Microsoft.Extensions.Hosting;

namespace ByteShelf.Server.Tests.Plugin
{
    /// <summary>Throws as it starts.</summary>
    public sealed class FailingHostedService : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("It was told to fail.");
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}
