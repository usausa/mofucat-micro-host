namespace Mofucat.MicroHost;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

#pragma warning disable IDE0032
#pragma warning disable CA1001
internal sealed class MicroHostBuilder : IMicroHostBuilder
{
    private readonly string[] args;

    private readonly ServiceCollection services = [];

    private readonly ConfigurationManager configuration;

    private readonly bool ownsConfiguration;

    private readonly HostEnvironment environment;

    private LoggingBuilder? loggingBuilder;

    private Func<IServiceProvider> createServiceProvider;

    private Action<object> configureContainer = _ => { };

    private bool built;

    public ConfigurationManager Configuration => configuration;

    public IHostEnvironment Environment => environment;

    public IServiceCollection Services => services;

    public ILoggingBuilder Logging
    {
        get
        {
            if (loggingBuilder is null)
            {
                services.AddLogging();
                loggingBuilder = new LoggingBuilder(services);
            }

            return loggingBuilder;
        }
    }

    public MicroHostBuilder(HostBuilderSettings? settings)
    {
        args = settings?.Args is { } a ? [.. a] : [];
        var useDefaults = !settings?.DisableDefaults ?? true;

        // Environment
        string contentRootPath;
        if (settings?.ContentRootPath is { } path)
        {
            if (String.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("ContentRootPath must not be empty.", nameof(settings));
            }

            contentRootPath = Path.GetFullPath(path);
        }
        else
        {
            contentRootPath = AppContext.BaseDirectory;
        }

        environment = new HostEnvironment(new PhysicalFileProvider(contentRootPath))
        {
            ApplicationName = settings?.ApplicationName,
            EnvironmentName = settings?.EnvironmentName ?? ((useDefaults && (args.Length > 0)) ? GetEnvironmentArgument() : null) ?? System.Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? "Production",
            ContentRootPath = contentRootPath
        };

        // Default service provider factory
        createServiceProvider = () =>
        {
            configureContainer(Services);
            return environment.IsDevelopment()
                ? Services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true })
                : Services.BuildServiceProvider();
        };

        // Configuration
        ownsConfiguration = settings?.Configuration is null;
        configuration = settings?.Configuration ?? new ConfigurationManager();

        // Add basic services
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(environment);

        // Default
        if (useDefaults)
        {
            AddDefaults(settings?.ReloadConfigurationOnChange ?? true);
        }
    }

    private string? GetEnvironmentArgument()
    {
        var provider = new CommandLineConfigurationProvider(args);
        provider.Load();
        return provider.TryGet(HostDefaults.EnvironmentKey, out var value) ? value : null;
    }

    private void AddDefaults(bool reloadOnChange)
    {
        configuration.AddJsonFile(environment.ContentRootFileProvider, "appsettings.json", optional: true, reloadOnChange: reloadOnChange);
        configuration.AddJsonFile(environment.ContentRootFileProvider, $"appsettings.{environment.EnvironmentName}.json", optional: true, reloadOnChange: reloadOnChange);
        configuration.AddEnvironmentVariables();
        if (args.Length > 0)
        {
            configuration.AddCommandLine(args);
        }

        Logging.AddConfiguration(configuration.GetSection("Logging"));
        Logging.AddConsole();
    }

    public void ConfigureContainer<TContainerBuilder>(IServiceProviderFactory<TContainerBuilder> factory, Action<TContainerBuilder>? configure = null)
        where TContainerBuilder : notnull
    {
        createServiceProvider = () =>
        {
            var containerBuilder = factory.CreateBuilder(Services);
            configureContainer(containerBuilder);
            return factory.CreateServiceProvider(containerBuilder);
        };

        configureContainer = containerBuilder => configure?.Invoke((TContainerBuilder)containerBuilder);
    }

    public IMicroHost Build()
    {
        if (built)
        {
            throw new InvalidOperationException("Build can only be called once.");
        }

        built = true;

        if (loggingBuilder is null)
        {
            services.TryAddSingleton<ILoggerFactory>(static provider =>
                new LoggerFactory(provider.GetServices<ILoggerProvider>(), new LoggerFilterOptions { MinLevel = LogLevel.Information }));
            services.TryAddSingleton(typeof(ILogger<>), typeof(Logger<>));
        }

        var serviceProvider = createServiceProvider();

        return new MicroHostImplement(args, serviceProvider, configuration, environment, ownsConfiguration);
    }
}
#pragma warning restore CA1001
#pragma warning restore IDE0032
