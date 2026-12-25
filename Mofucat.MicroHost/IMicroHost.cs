namespace Mofucat.MicroHost;

public interface IMicroHost : IAsyncDisposable
{
    IServiceProvider Services { get; }

    ValueTask RunAsync(CancellationToken cancellationToken = default);
}
