namespace Sample.TauriPlugIn;

using Microsoft.Extensions.DependencyInjection;
using TauriDotNetBridge.Contracts; 

public class PlugIn : IPlugIn
{
    public void Initialize(IServiceCollection services)
    {
        services.AddSingleton<ServiceMediator>();
        services.AddSingleton<HomeController>();
        services.AddSingleton<AppState>();
        services.AddSingleton<IHostedService, NewsFeed>();
        services.AddSingleton<IHostedService, KeyInputListener>();
 
    }
}
