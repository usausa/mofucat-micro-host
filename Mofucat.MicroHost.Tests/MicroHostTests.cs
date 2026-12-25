namespace Mofucat.MicroHost;

using System.Runtime.InteropServices;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Primitives;

public sealed class MicroHostTests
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

    [Fact]
    public async Task ArgumentsArePassedToRunner()
    {
        var runner = new ArgumentsRunner();
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { Args = ["command", "--name=value"], DisableDefaults = true });
        builder.Services.AddSingleton<IHostRunner>(runner);
        await using var host = builder.Build();

        await host.RunAsync(Cancel);

        Assert.Equal(["command", "--name=value"], runner.Arguments);
    }

    [Fact]
    public void FirstSignalRequestsStopAndSecondSignalEndsProcess()
    {
        var first = new PosixSignalContext(PosixSignal.SIGINT);
        var second = new PosixSignalContext(PosixSignal.SIGINT);
        using var cts = new CancellationTokenSource();

        MicroHostImplement.HandleSignal(first, cts);

        Assert.True(first.Cancel);
        Assert.True(cts.IsCancellationRequested);

        MicroHostImplement.HandleSignal(second, cts);

        Assert.False(second.Cancel);
    }

    [Fact]
    public async Task DisposeReleasesServicesBeforeConfigurationAndFileProvider()
    {
        var disposed = new List<string>();
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { DisableDefaults = true });
        ((IConfigurationBuilder)builder.Configuration).Add(new TestConfigurationSource(disposed));
        builder.Environment.ContentRootFileProvider = new TestFileProvider(disposed);
        builder.Services.AddSingleton(_ => new TestService(disposed));
        var host = builder.Build();
        host.Services.GetRequiredService<TestService>();

        await host.DisposeAsync();

        Assert.Equal([nameof(TestService), nameof(TestConfigurationProvider), nameof(TestFileProvider)], disposed);
    }

    [Fact]
    public async Task DisposeReleasesDefaultFileProviderWhenReplaced()
    {
        var disposed = new List<string>();
        using var configuration = new ConfigurationManager();
        using var fileProvider = new TestPhysicalFileProvider(disposed);
        var environment = new HostEnvironment(fileProvider) { ContentRootFileProvider = new TestFileProvider(disposed) };
        var host = new MicroHostImplement([], new ServiceCollection().BuildServiceProvider(), configuration, environment, true);

        await host.DisposeAsync();

        Assert.Equal([nameof(TestFileProvider), nameof(TestPhysicalFileProvider)], disposed);
    }

    [Fact]
    public async Task DisposeDoesNotReleaseConfigurationGivenInSettings()
    {
        var disposed = new List<string>();
        using var configuration = new ConfigurationManager();
        ((IConfigurationBuilder)configuration).Add(new TestConfigurationSource(disposed));
        var host = MicroHost.CreateBuilder(new HostBuilderSettings { Configuration = configuration, DisableDefaults = true }).Build();

        await host.DisposeAsync();

        Assert.Empty(disposed);
    }

    [Fact]
    public void PublicTypeNamesDoNotConflictWithHostingAbstractions()
    {
        var names = typeof(IHost).Assembly.GetExportedTypes().Select(static x => x.Name);

        Assert.Empty(typeof(HostBuilderSettings).Assembly.GetExportedTypes().Select(static x => x.Name).Intersect(names));
    }

    private static IMicroHost CreateHost(params IHostRunner[] runners)
    {
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { DisableDefaults = true });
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

        public async ValueTask RunAsync(string[] args, CancellationToken cancellationToken)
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

        public async ValueTask RunAsync(string[] args, CancellationToken cancellationToken)
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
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

    private sealed class ArgumentsRunner : IHostRunner
    {
        public string[] Arguments { get; private set; } = [];

        public ValueTask RunAsync(string[] args, CancellationToken cancellationToken)
        {
            Arguments = args;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TestService : IDisposable
    {
        private readonly List<string> disposed;

        public TestService(List<string> disposed)
        {
            this.disposed = disposed;
        }

        public void Dispose() => disposed.Add(nameof(TestService));
    }

    private sealed class TestConfigurationSource : IConfigurationSource
    {
        private readonly List<string> disposed;

        public TestConfigurationSource(List<string> disposed)
        {
            this.disposed = disposed;
        }

        public IConfigurationProvider Build(IConfigurationBuilder builder) => new TestConfigurationProvider(disposed);
    }

    private sealed class TestConfigurationProvider : ConfigurationProvider, IDisposable
    {
        private readonly List<string> disposed;

        public TestConfigurationProvider(List<string> disposed)
        {
            this.disposed = disposed;
        }

        public void Dispose() => disposed.Add(nameof(TestConfigurationProvider));
    }

    private sealed class TestFileProvider : IFileProvider, IDisposable
    {
        private readonly List<string> disposed;

        public TestFileProvider(List<string> disposed)
        {
            this.disposed = disposed;
        }

        public IFileInfo GetFileInfo(string subpath) => new NotFoundFileInfo(subpath);

        public IDirectoryContents GetDirectoryContents(string subpath) => NotFoundDirectoryContents.Singleton;

        public IChangeToken Watch(string filter) => NullChangeToken.Singleton;

        public void Dispose() => disposed.Add(nameof(TestFileProvider));
    }

    private sealed class TestPhysicalFileProvider : PhysicalFileProvider
    {
        private readonly List<string> disposed;

        public TestPhysicalFileProvider(List<string> disposed)
            : base(AppContext.BaseDirectory)
        {
            this.disposed = disposed;
        }

        protected override void Dispose(bool disposing)
        {
            disposed.Add(nameof(TestPhysicalFileProvider));
            base.Dispose(disposing);
        }
    }
}
