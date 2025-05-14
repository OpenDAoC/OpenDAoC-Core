namespace Sample.TauriPlugIn;

using System;
using System.Threading;
using TauriDotNetBridge.Contracts;
using static Sample.TauriPlugIn.NewsFeed;


public class KeyInputListener : IHostedService
{  
    IEventPublisher publisher = null; 

ServiceMediator _mediator = null;

    public KeyInputListener(IEventPublisher publisher, ServiceMediator mediator)
    { 
        _mediator = mediator;
        this.publisher = publisher;
        mediator.KeyInputListener = this;
    }
     
     const int HOTKEY_ID = 0001;
     public bool registeredHotkeys = false;
     public const int VK_J = 0x4A;


    public void RegisterHotkeys() {
        
        if (_mediator.NewsFeed == null || _mediator.NewsFeed .daocHwnd == 0) { 
            Console.WriteLine("null sutffs");
        }
            NativeMethods.RegisterHotKey(_mediator.NewsFeed.daocHwnd, HOTKEY_ID, 0, (int)VK_J);
            Console.WriteLine($"Registered hotkey");
    }
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine($"KeyInputListener started 22");
 
 /*
        // Message loop to catch hotkey presses
        MSG msg = new MSG();
        while (NativeMethods.GetMessage(out msg, IntPtr.Zero, 0, 0))
        {
            if (msg.message == 0x0312) {
                 Console.WriteLine($"message hotkey");
            }
            
            if (msg.message == 0x0312 && msg.wParam.ToInt32() == HOTKEY_ID) // WM_HOTKEY
            {
                /f*if (NativeMethods.IsGameProcessInForeground())
                {
                    Console.WriteLine("Hotkey triggered: Opening journal");
                }*f/
                    Console.WriteLine("Hotkey triggered: Opening journal");
            }
            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessage(ref msg);
        }
 */
    } 
}
