namespace Sample.TauriPlugIn;

using TauriDotNetBridge.Contracts;

public class NewsFeed(IEventPublisher publisher) : IHostedService
{
    static ForegroundWindowListener listener = null;
    static nint daocHwnd = 0;
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine($"News feed started 22");

        /*

    
            bt-launcher downloads the file to update/BlackthornLauncher.exe, update/dotnet 
            when done, we launch BlackthornLauncherUpdater.exe, and exit the current program 
            BlackthornLauncherUpdater.exe:
                Move from update/blackthornlauncher.exe to BlackthornLauncher.exe
                Move from update/dotnet to dotnet
                Delete update/
                Launch BlackthornLauncher.exe
         

        */
     

        listener = new ForegroundWindowListener();
        listener.ForegroundWindowChanged += (hwnd) =>
        {
            // Get the title of the foreground window (optional)
            string windowTitle = NativeMethods.GetWindowTitle(hwnd);
            if (string.IsNullOrEmpty(windowTitle) || windowTitle == "Task Switching") {
                return;
            }
            
            bool isDAoCActive = !string.IsNullOrEmpty(windowTitle) && (windowTitle == "Dark Age of Camelot © 2001-2021 Electronic Arts Inc. All Rights Reserved." || windowTitle.StartsWith("BTUI -"));
            publisher.Publish("isGameActive", isDAoCActive);
            if (isDAoCActive)
            {
                Console.WriteLine($"DaoC is active!");
            }
            else
            {
                Console.WriteLine($"DaoC is not active!");
            }
            if (windowTitle == "Dark Age of Camelot © 2001-2021 Electronic Arts Inc. All Rights Reserved.") {
                daocHwnd = hwnd;
            }
            if (!string.IsNullOrEmpty(windowTitle) && windowTitle.StartsWith("BTUI") && daocHwnd != 0)
            {
                // Bring the DaoC window to the foreground
                Console.WriteLine($"Bringing DaoC to the foreground");
                NativeMethods.SetForegroundWindow(daocHwnd);
                // SetForegroundWindow(hwnd);
            } 
            switch (windowTitle)
            {
                case "Dark Age of Camelot © 2001-2021 Electronic Arts Inc. All Rights Reserved.":
                    Console.WriteLine($"DaoC!");
                    break;
                default:
                    break;
            }
            
            Console.WriteLine($"{DateTime.UtcNow} Foreground window changed to: {windowTitle} (HWND: {hwnd})");
        };

        listener.StartListening();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            Console.WriteLine($"{DateTime.Now}|Publishing news");
            publisher.Publish("news-feed", $"josh News from C# at {DateTime.Now}");
        }
    }
}
