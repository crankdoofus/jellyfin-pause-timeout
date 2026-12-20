using Jellyfin.Plugin.PauseTimeout.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.PauseTimeout;

/// <summary>
/// Registers plugin services with Jellyfin's dependency injection container.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<NotificationService>();
        serviceCollection.AddSingleton<PauseTimeoutService>();
        serviceCollection.AddHostedService(sp => sp.GetRequiredService<PauseTimeoutService>());
    }
}
