namespace Sample.TauriPlugIn;

using Microsoft.Extensions.DependencyInjection;
using TauriDotNetBridge.Contracts; 

public class PlugIn : IPlugIn
{
    public void Initialize(IServiceCollection services)
    {
        services.AddSingleton<ServiceMediator>();
        services.AddSingleton<NewsFeed>();
        services.AddSingleton<KeyInputListener>();
        services.AddSingleton<HomeController>();
        services.AddSingleton<AppState>();
        services.AddSingleton<IHostedService>(provider => provider.GetService<NewsFeed>());
        services.AddSingleton<IHostedService>(provider => provider.GetService<KeyInputListener>());
 
    }
}
