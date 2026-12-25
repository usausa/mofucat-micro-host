# Mofucat.MicroHost

[![NuGet](https://img.shields.io/nuget/v/Mofucat.MicroHost.svg)](https://www.nuget.org/packages/Mofucat.MicroHost)

Lightweight host builder for .NET applications.

## Basic usage

Implement `IHostRunner` and register it with the DI container:

```csharp
var builder = MicroHost.CreateBuilder(args);

builder.Services.AddSingleton<IHostRunner, MyRunner>();

await using var host = builder.Build();
await host.RunAsync();
```

```csharp
internal sealed class MyRunner : IHostRunner
{
    public ValueTask RunAsync(string[] args, CancellationToken cancellationToken)
    {
        Console.WriteLine("Hello!");
        return ValueTask.CompletedTask;
    }
}
```

- Ctrl+C and SIGTERM cancel the `CancellationToken` passed to the runners.
- Runners are started in registration order and run concurrently. If one fails, the others are canceled.
- A runner that blocks (e.g. console input) delays the following ones. Call `await Task.Yield()` first to avoid this.
- `IHostedService` is not started.

## Settings

```csharp
var builder = MicroHost.CreateBuilder(new HostBuilderSettings
{
    Args = args,
    // Default: --environment argument, DOTNET_ENVIRONMENT, or Production
    EnvironmentName = "Development",
    // Location of appsettings.json (default: AppContext.BaseDirectory)
    ContentRootPath = Directory.GetCurrentDirectory()
});
```
