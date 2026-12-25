namespace Mofucat.MicroHost;

using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

#pragma warning disable IDE0032
internal sealed class MicroHostImplement : IMicroHost
{
    private readonly string[] args;

    private readonly IServiceProvider serviceProvider;

    private readonly IConfigurationRoot configuration;

    private readonly HostEnvironment environment;

    private readonly bool ownsConfiguration;

    public IServiceProvider Services => serviceProvider;

    public MicroHostImplement(string[] args, IServiceProvider serviceProvider, IConfigurationRoot configuration, HostEnvironment environment, bool ownsConfiguration)
    {
        this.args = args;
        this.serviceProvider = serviceProvider;
        this.configuration = configuration;
        this.environment = environment;
        this.ownsConfiguration = ownsConfiguration;
    }

    public async ValueTask DisposeAsync()
    {
        if (serviceProvider is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else if (serviceProvider is IDisposable disposable)
        {
            disposable.Dispose();
        }

        if (ownsConfiguration)
        {
            (configuration as IDisposable)?.Dispose();
        }

        (environment.ContentRootFileProvider as IDisposable)?.Dispose();
        environment.DefaultFileProvider.Dispose();
    }

    public async ValueTask RunAsync(CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // ReSharper disable AccessToDisposedClosure
        var handler = new Action<PosixSignalContext>(context => HandleSignal(context, cts));
        // ReSharper restore AccessToDisposedClosure
        using var sigInt = PosixSignalRegistration.Create(PosixSignal.SIGINT, handler);
        using var sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, handler);

        var failure = new StrongBox<ExceptionDispatchInfo?>();
        IHostRunner[] runners = [.. serviceProvider.GetServices<IHostRunner>()];
        var tasks = new Task[runners.Length];
#pragma warning disable CA2025
        for (var i = 0; i < runners.Length; i++)
        {
            tasks[i] = RunRunnerAsync(runners[i], cts, failure);
        }
#pragma warning restore CA2025

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Ignore
        }

        failure.Value?.Throw();
    }

    private async Task RunRunnerAsync(IHostRunner runner, CancellationTokenSource cts, StrongBox<ExceptionDispatchInfo?> failure)
    {
        try
        {
            await runner.RunAsync(args, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when ((ex is not OperationCanceledException) || !cts.IsCancellationRequested)
        {
            Interlocked.CompareExchange(ref failure.Value, ExceptionDispatchInfo.Capture(ex), null);
            await cts.CancelAsync().ConfigureAwait(false);
        }
    }

    internal static void HandleSignal(PosixSignalContext context, CancellationTokenSource cancellationTokenSource)
    {
        context.Cancel = !cancellationTokenSource.IsCancellationRequested;
        cancellationTokenSource.Cancel();
    }
}
#pragma warning restore IDE0032
