namespace Mofucat.MicroHost;

#pragma warning disable CA1724
public static class MicroHost
{
    public static IMicroHostBuilder CreateBuilder(HostBuilderSettings? setting = null) =>
        new MicroHostBuilder(setting);

    public static IMicroHostBuilder CreateBuilder(string[] args) =>
        new MicroHostBuilder(new HostBuilderSettings { Args = args });
}
#pragma warning restore CA1724
