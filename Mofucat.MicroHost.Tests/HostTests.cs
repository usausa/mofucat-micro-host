namespace Mofucat.MicroHost;

using Microsoft.Extensions.DependencyInjection;

public sealed class HostTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunnerTaskCanceledWithoutTokenPropagates()
    {
        var exception = new TaskCanceledException();
        await using var host = CreateHost(new ThrowingRunner(exception, Task.CompletedTask));

        var run = host.RunAsync(Cancel).AsTask();

        var actual = await Assert.ThrowsAsync<TaskCanceledException>(() => run);
        Assert.Same(exception, actual);
    }

    [Fact]
    public async Task RunnerTaskCanceledWithoutTokenStopsOtherRunners()
    {
        var exception = new TaskCanceledException();
        var waiting = new WaitingRunner();
        await using var host = CreateHost(new ThrowingRunner(exception, waiting.Started), waiting);

        var run = host.RunAsync(Cancel).AsTask();

        var actual = await Assert.ThrowsAsync<TaskCanceledException>(() => run);
        Assert.Same(exception, actual);
        Assert.True(waiting.Stopped);
    }

    [Fact]
    public async Task ExternalCancellationEndsNormally()
    {
        var waiting = new WaitingRunner();
        await using var host = CreateHost(waiting);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        var run = host.RunAsync(cts.Token).AsTask();
        await waiting.Started.ConfigureAwait(true);
        await cts.CancelAsync();
        await run.ConfigureAwait(true);

        Assert.True(waiting.Stopped);
    }

    [Fact]
    public async Task RunnerTaskCanceledAfterExternalCancellationEndsNormally()
    {
        var waiting = new WaitingRunner(new TaskCanceledException());
        await using var host = CreateHost(waiting);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        var run = host.RunAsync(cts.Token).AsTask();
        await waiting.Started.ConfigureAwait(true);
        await cts.CancelAsync();
        await run.ConfigureAwait(true);

        Assert.True(waiting.Stopped);
    }

    [Fact]
    public async Task RunnerExceptionPropagates()
    {
        var exception = new InvalidOperationException();
        await using var host = CreateHost(new ThrowingRunner(exception, Task.CompletedTask));

        var run = host.RunAsync(Cancel).AsTask();

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => run);
        Assert.Same(exception, actual);
    }

    private static IHost CreateHost(params IHostRunner[] runners)
    {
        var builder = Host.CreateBuilder(new HostBuilderSettings { DisableDefaults = true });
        foreach (var runner in runners)
        {
            builder.Services.AddSingleton(runner);
        }
        return builder.Build();
    }

    private sealed class ThrowingRunner : IHostRunner
    {
        private readonly Exception exception;

        private readonly Task trigger;

        public ThrowingRunner(Exception exception, Task trigger)
        {
            this.exception = exception;
            this.trigger = trigger;
        }

        public async ValueTask RunAsync(string[] args, CancellationToken cancellation)
        {
            await trigger.ConfigureAwait(false);
            throw exception;
        }
    }

    private sealed class WaitingRunner : IHostRunner
    {
        private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly Exception? stopException;

        public Task Started => started.Task;

        public bool Stopped { get; private set; }

        public WaitingRunner(Exception? stopException = null)
        {
            this.stopException = stopException;
        }

        public async ValueTask RunAsync(string[] args, CancellationToken cancellation)
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopException is not null)
            {
                throw stopException;
            }
            finally
            {
                Stopped = true;
            }
        }
    }
}
