namespace Mofucat.MicroHost;

using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

internal sealed class HostEnvironment : IHostEnvironment
{
    [AllowNull]
    public string ApplicationName
    {
        get => field ??= AppDomain.CurrentDomain.FriendlyName;
        set;
    }

    public string EnvironmentName { get; set; } = default!;

    public string ContentRootPath { get; set; } = default!;

    public IFileProvider ContentRootFileProvider { get; set; }

    public PhysicalFileProvider DefaultFileProvider { get; }

    public HostEnvironment(PhysicalFileProvider defaultFileProvider)
    {
        ContentRootFileProvider = defaultFileProvider;
        DefaultFileProvider = defaultFileProvider;
    }
}
