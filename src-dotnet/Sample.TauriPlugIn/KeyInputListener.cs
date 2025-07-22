namespace Sample.TauriPlugIn;

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using TauriDotNetBridge.Contracts;
using static NativeMethods;
using static Sample.TauriPlugIn.NewsFeed;


public class KeyInputListener : IHostedService
{  
    IEventPublisher publisher = null; 

ServiceMediator _mediator = null;
NewsFeed _newsFeed = null;

    public KeyInputListener(IEventPublisher publisher, ServiceMediator mediator, NewsFeed newsFeed)
    { 
        _mediator = mediator;
        _newsFeed = newsFeed;
        this.publisher = publisher;
        mediator.KeyInputListener = this;
    }
     
     const int HOTKEY_ID = 0001;
     public bool registeredHotkeys = false;
     public const int VK_J = 0x4A;


 LowLevelKeyboardProc _proc = null;
 
    private IntPtr _hookID = IntPtr.Zero;

 
    public IntPtr RegisterHotkeys() {
        Process[] processes = Process.GetProcessesByName("game1127.dll"); // Fixed: removed .dll extension
        _proc = HookCallback;
        if (_newsFeed == null || NewsFeed.daocHwnd == 0) { 
            Console.WriteLine("null sutffs");
        }
        
        // Add error handling for process search
        if (processes.Length == 0) {
            Console.WriteLine("Game process not found");
            return IntPtr.Zero;
        }
        
        Process targetProcess = processes[0];
          //  NativeMethods.RegisterHotKey(_newsFeed.daocHwnd, HOTKEY_ID, 0, (int)VK_J);
        Console.WriteLine($"HotterKeys daochwnd " + NewsFeed.daocHwnd);
        uint threadIdd = NativeMethods.GetWindowThreadProcessId(NewsFeed.daocHwnd , out _);
        uint threadId = GetWindowThreadProcessId(targetProcess.MainWindowHandle, out _);
        Console.WriteLine($"HotterKeys threadId " + threadId);
        Console.WriteLine($"HotterKeys threadId old " + threadIdd);
        using (Process curProcess = Process.GetCurrentProcess())
        using (ProcessModule curModule = curProcess.MainModule)
        {
        Console.WriteLine($"HotterKeys moudlename " + curModule.ModuleName);
        Console.WriteLine($"HotterKeys modulehandle " + NativeMethods.GetModuleHandle(curModule.ModuleName));
            
            // Fixed: Use 0 for threadId for low-level keyboard hook (global hook)
            _hookID = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _proc,
                NativeMethods.GetModuleHandle(curModule.ModuleName), 0);
                
            if (_hookID == IntPtr.Zero) {
                int error = Marshal.GetLastWin32Error();
                Console.WriteLine($"SetWindowsHookEx failed with error: {error}");
            } else {
                Console.WriteLine($"Hook successfully installed: {_hookID}");
            }
                
            return _hookID;
        } 
    }
    

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int vkCode = Marshal.ReadInt32(lParam);
                Console.WriteLine($"Key  : {vkCode}");
            /*
            Keys key = (Keys)vkCode;

            // Get the instance to raise events
            var instance = GetInstance();
            
            if (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN)
            {
                instance?.KeyDown?.Invoke(instance, key);
                Console.WriteLine($"Key pressed: {key}");
            }
            else if (wParam == (IntPtr)WM_KEYUP || wParam == (IntPtr)WM_SYSKEYUP)
            {
                instance?.KeyUp?.Invoke(instance, key);
                Console.WriteLine($"Key released: {key}");
            }*/
        }

        return CallNextHookEx(_hookID, nCode, wParam, lParam);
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
