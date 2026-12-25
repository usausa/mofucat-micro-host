namespace Mofucat.MicroHost;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

public sealed class MicroHostBuilderTests
{
    private const string EnvironmentVariable = "DOTNET_ENVIRONMENT";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("--environment", "Staging")]
    [InlineData("--environment=Staging")]
    public void EnvironmentArgumentSetsEnvironmentName(params string[] args)
    {
        var builder = MicroHost.CreateBuilder(args);

        Assert.Equal("Staging", builder.Environment.EnvironmentName);
    }

    [Fact]
    public void EnvironmentArgumentPrecedesEnvironmentVariable()
    {
        var previous = Environment.GetEnvironmentVariable(EnvironmentVariable);
        Environment.SetEnvironmentVariable(EnvironmentVariable, "Variable");
        try
        {
            Assert.Equal("Variable", MicroHost.CreateBuilder(["--other", "Staging"]).Environment.EnvironmentName);
            Assert.Equal("Staging", MicroHost.CreateBuilder(["--environment", "Staging"]).Environment.EnvironmentName);
        }
        finally
        {
            Environment.SetEnvironmentVariable(EnvironmentVariable, previous);
        }
    }

    [Fact]
    public void EnvironmentNameSettingPrecedesArgument()
    {
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { Args = ["--environment", "Staging"], EnvironmentName = "Test" });

        Assert.Equal("Test", builder.Environment.EnvironmentName);
    }

    [Fact]
    public void ArgumentsAreNotParsedWhenDefaultsAreDisabled()
    {
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { Args = ["-x=1", "--environment", "Staging"], DisableDefaults = true });

        Assert.NotEqual("Staging", builder.Environment.EnvironmentName);
    }

    [Fact]
    public void ApplicationNameDefaultsToEntryAssemblyName()
    {
        Assert.Equal("Mofucat.MicroHost.Tests", MicroHost.CreateBuilder().Environment.ApplicationName);
        Assert.Equal("Sample", MicroHost.CreateBuilder(new HostBuilderSettings { ApplicationName = "Sample" }).Environment.ApplicationName);
    }

    [Fact]
    public async Task LoggingConfigurationAddedLaterIsApplied()
    {
        var builder = MicroHost.CreateBuilder();
        builder.Configuration.AddInMemoryCollection([new KeyValuePair<string, string?>("Logging:LogLevel:Default", "Debug")]);
        await using var host = builder.Build();

        var log = host.Services.GetRequiredService<ILogger<MicroHostBuilderTests>>();

        Assert.True(log.IsEnabled(LogLevel.Debug));
    }

    [Fact]
    public async Task LoggerIsAvailableWhenDefaultsAreDisabled()
    {
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { DisableDefaults = true });
        builder.Logging.AddConsole();
        await using var host = builder.Build();

        var log = host.Services.GetRequiredService<ILogger<MicroHostBuilderTests>>();

        Assert.True(log.IsEnabled(LogLevel.Information));
    }

    [Fact]
    public async Task LoggerIsAvailableWhenLoggingIsNotConfigured()
    {
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { DisableDefaults = true });
        await using var host = builder.Build();

        var log = host.Services.GetRequiredService<ILogger<MicroHostBuilderTests>>();

        Assert.False(log.IsEnabled(LogLevel.Critical));
    }

    [Fact]
    public async Task LoggerUsesProviderAddedToServices()
    {
        using var provider = new TestLoggerProvider();
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { DisableDefaults = true });
        builder.Services.AddSingleton<ILoggerProvider>(provider);
        await using var host = builder.Build();

        var log = host.Services.GetRequiredService<ILogger<MicroHostBuilderTests>>();

        Assert.True(log.IsEnabled(LogLevel.Information));
        Assert.False(log.IsEnabled(LogLevel.Debug));
    }

    [Fact]
    public async Task LoggerFactoryAddedToServicesIsNotReplaced()
    {
        using var factory = new LoggerFactory();
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { DisableDefaults = true });
        builder.Services.AddSingleton<ILoggerFactory>(factory);
        await using var host = builder.Build();

        Assert.Same(factory, host.Services.GetRequiredService<ILoggerFactory>());
        Assert.NotNull(host.Services.GetRequiredService<ILogger<MicroHostBuilderTests>>());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void EmptyContentRootPathThrows(string path)
    {
        Assert.Throws<ArgumentException>("settings", () => MicroHost.CreateBuilder(new HostBuilderSettings { ContentRootPath = path }));
    }

    [Fact]
    public async Task ConfigurationIsReadFromFilesThenVariablesThenArguments()
    {
        var directory = Directory.CreateTempSubdirectory("Mofucat.MicroHost.Tests.");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "appsettings.json"), """{ "MicroHostTest": { "File": "File", "Environment": "File", "Variable": "File", "Argument": "File" } }""", Cancel);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "appsettings.Test.json"), """{ "MicroHostTest": { "Environment": "Environment", "Variable": "Environment", "Argument": "Environment" } }""", Cancel);
            Environment.SetEnvironmentVariable("MicroHostTest__Variable", "Variable");
            Environment.SetEnvironmentVariable("MicroHostTest__Argument", "Variable");
            var builder = MicroHost.CreateBuilder(new HostBuilderSettings { Args = ["--MicroHostTest:Argument=Argument"], ContentRootPath = directory.FullName, EnvironmentName = "Test" });
            await using var host = builder.Build();

            var section = host.Services.GetRequiredService<IConfiguration>().GetSection("MicroHostTest");

            Assert.All(section.GetChildren(), static x => Assert.Equal(x.Key, x.Value));
            Assert.Equal(4, section.GetChildren().Count());
        }
        finally
        {
            Environment.SetEnvironmentVariable("MicroHostTest__Variable", null);
            Environment.SetEnvironmentVariable("MicroHostTest__Argument", null);
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task ContainerIsCreatedByConfiguredFactory()
    {
        var factory = new TestServiceProviderFactory();
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { DisableDefaults = true });
        builder.ConfigureContainer(factory, static x => x.Services.AddSingleton("Configured"));
        builder.Services.AddSingleton<TestLoggerProvider>();

        await using var host = builder.Build();

        Assert.Same(factory.ServiceProvider, host.Services);
        Assert.Equal("Configured", host.Services.GetRequiredService<string>());
        Assert.NotNull(host.Services.GetRequiredService<TestLoggerProvider>());
    }

    [Fact]
    public async Task ServicesAreValidatedOnlyInDevelopment()
    {
        await using var development = CreateBuilder("Development", false).Build();
        await using var production = CreateBuilder("Production", true).Build();

        Assert.Throws<AggregateException>(() => CreateBuilder("Development", true).Build());

        static IMicroHostBuilder CreateBuilder(string environmentName, bool captive)
        {
            var builder = MicroHost.CreateBuilder(new HostBuilderSettings { EnvironmentName = environmentName });
            builder.Services.AddScoped<ScopedService>();
            if (captive)
            {
                builder.Services.AddSingleton<CaptiveService>();
            }
            return builder;
        }
    }

    [Fact]
    public async Task SecondBuildThrows()
    {
        var builder = MicroHost.CreateBuilder(new HostBuilderSettings { DisableDefaults = true });
        await using var host = builder.Build();

        Assert.Throws<InvalidOperationException>(builder.Build);
    }

    public sealed class ScopedService;

    public sealed class CaptiveService
    {
        public ScopedService Service { get; }

        public CaptiveService(ScopedService service)
        {
            Service = service;
        }
    }

    private sealed class TestContainerBuilder
    {
        public IServiceCollection Services { get; }

        public TestContainerBuilder(IServiceCollection services)
        {
            Services = services;
        }
    }

    private sealed class TestServiceProviderFactory : IServiceProviderFactory<TestContainerBuilder>
    {
        public IServiceProvider? ServiceProvider { get; private set; }

        public TestContainerBuilder CreateBuilder(IServiceCollection services) => new(services);

        public IServiceProvider CreateServiceProvider(TestContainerBuilder containerBuilder) => ServiceProvider = containerBuilder.Services.BuildServiceProvider();
    }

    private sealed class TestLoggerProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new TestLogger();

        public void Dispose()
        {
        }
    }

    private sealed class TestLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }
    }
}
