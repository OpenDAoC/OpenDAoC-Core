namespace Sample.TauriPlugIn;

using Microsoft.Extensions.DependencyInjection;
using TauriDotNetBridge.Contracts; 

public class PlugIn : IPlugIn
{
    public void Initialize(IServiceCollection services)
    {
        services.AddSingleton<HomeController>();
        services.AddSingleton<AppState>();
        services.AddSingleton<IHostedService, NewsFeed>();
 
    }
}
