namespace Sample.TauriPlugIn;

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Diagnostics;
using TauriDotNetBridge.Contracts;

public class NewsFeed : IHostedService
{
    private readonly ServiceMediator _mediator;
    IEventPublisher publisher = null;
    KeyInputListener keyInputListener = null;
    public NewsFeed(IEventPublisher publisher, ServiceMediator mediator)
    { 
        this.keyInputListener = mediator.KeyInputListener;
        this.publisher = publisher;
        this._mediator = mediator;
        this._mediator.NewsFeed = this;
    }
    static ForegroundWindowListener listener = null;
    public static nint daocHwnd = 0;
    public bool IsInInput { get; set; } = false;   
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
        listener.ForegroundWindowChanged += async(hwnd) =>
        {
            // Get the title of the foreground window (optional)
            string windowTitle = NativeMethods.GetWindowTitle(hwnd);
            if (string.IsNullOrEmpty(windowTitle) || windowTitle == "Task Switching") {
                return;
            }
          //  await Task.Delay(1000);
            // Check if an input control is currently focused in the foreground window
          /*  bool isInputFocused = NativeMethods.IsInputControlFocused(hwnd);
            
            // Update the IsInInput property based on the detected focus state
            if (isInputFocused != IsInInput)
            {
                IsInInput = isInputFocused;
                Console.WriteLine($"Input focus changed to: {IsInInput}");
            }*/
            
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
                NewsFeed.daocHwnd = hwnd;
                if (_mediator.KeyInputListener == null) {
                    Console.WriteLine($"null keyInputListener");
                }
                Console.WriteLine($"HotterKeys registeredHotkeys: {_mediator.KeyInputListener.registeredHotkeys}");
                if (!_mediator.KeyInputListener.registeredHotkeys)
                {
                Console.WriteLine($"HotterKeys registering");
                    _mediator.KeyInputListener.registeredHotkeys = true;
                  //  var ke = _mediator.KeyInputListener.RegisterHotkeys();
                //Console.WriteLine($"HotterKeys registered " + ke);
                    // Register the hotkey (Ctrl + Shift + F1)
                }
            }
            if (!string.IsNullOrEmpty(windowTitle) && windowTitle.StartsWith("BTUI") && NewsFeed.daocHwnd != 0)
            {
                publisher.Publish("request-focus-change", $"now");
                // Only bring the DaoC window to the foreground if not in input
                if (!IsInInput)
                {
                    Console.WriteLine($"Bringing DaoC to the foreground");
                    //NativeMethods.SetForegroundWindow(daocHwnd);
                }
                else
                {
                    Console.WriteLine($"Not bringing DaoC to the foreground because user is in input (detected:  )");
                }
            } 
            switch (windowTitle)
            {
                case "Dark Age of Camelot © 2001-2021 Electronic Arts Inc. All Rights Reserved.":
                    Console.WriteLine($"DaoC!");
                    break;
                default:
                    break;
            }
            
            Console.WriteLine($"{DateTime.UtcNow} Foreground window changed to: {windowTitle} (HWND: {hwnd}) - Input focused:");
        };
 

        listener.StartListening();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            Console.WriteLine($"{DateTime.Now}|Publishing news");
            publisher.Publish("news-feed", $"josh News from C# at {DateTime.Now}");
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public IntPtr hwnd;     // Handle to the window that's receiving the message
        public uint message;    // The message identifier (like WM_HOTKEY, WM_KEYDOWN, etc.)
        public IntPtr wParam;   // Additional message-specific information
        public IntPtr lParam;   // Additional message-specific information
        public uint time;       // The time when the message was posted
        public System.Drawing.Point pt;  // The cursor position when the message was posted
    }
}
