 

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection.Metadata;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using static Sample.TauriPlugIn.NewsFeed;
public static class NativeMethods
 {
    [DllImport("user32.dll")]
     public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

     [DllImport("kernel32.dll")]
     private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, uint processId);

     [DllImport("kernel32.dll")]
     private static extern bool CloseHandle(IntPtr hObject);

     [DllImport("psapi.dll")]
     private static extern uint GetModuleFileNameEx(IntPtr hProcess, IntPtr hModule, [Out] char[] lpBaseName, uint nSize);

     [DllImport("user32.dll")]
     public static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);

     [DllImport("user32.dll")]
     public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

 // Required for message loop
        [DllImport("user32.dll")]
        public static extern bool GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    public static extern bool TranslateMessage([In] ref MSG lpMsg);

    [DllImport("user32.dll")]
    public static extern IntPtr DispatchMessage([In] ref MSG lpMsg);

    
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern IntPtr GetModuleHandle(string lpModuleName);
     

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode,
        IntPtr wParam, IntPtr lParam);
    public const int WH_KEYBOARD_LL = 13;
    public const int WM_KEYDOWN = 0x0100;
    public const int WM_KEYUP = 0x0101;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_SYSKEYUP = 0x0105;

    public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook,
        LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);


     [Flags]
     public enum KeyModifier
     {
         None = 0,
         Alt = 1,
         Control = 2,
         Shift = 4,
         WinKey = 8
     }
        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
        
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    
    // New API functions for input detection
    [DllImport("user32.dll")]
    public static extern IntPtr GetFocus();
    
    [DllImport("user32.dll")]
    public static extern IntPtr GetActiveWindow();
    
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    
    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();
    
    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();
    
    [StructLayout(LayoutKind.Sequential)]
    public struct GUITHREADINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public System.Drawing.Rectangle rcCaret;
    }
    
    [DllImport("user32.dll")]
    public static extern bool GetGUIThreadInfo(uint idThread, out GUITHREADINFO lpgui);
    
    public static string GetWindowTitle(IntPtr hwnd)
    {
        const int nChars = 256;
        StringBuilder Buff = new StringBuilder(nChars);
        if (GetWindowText(hwnd, Buff, nChars) > 0)
        {
            return Buff.ToString();
        }
        return null;
    }
    
    public static string GetWindowClassName(IntPtr hwnd)
    {
        const int nChars = 256;
        StringBuilder className = new StringBuilder(nChars);
        if (GetClassName(hwnd, className, nChars) > 0)
        {
            return className.ToString();
        }
        return null;
    }
    
    public static bool IsInputControlFocusedSimple()
    {
        try
        {
            Console.WriteLine($"[DEBUG] Trying simple approach");
            
            // Get the active window
            IntPtr activeWindow = GetActiveWindow();
            Console.WriteLine($"[DEBUG] Active window: {activeWindow}");
            
            if (activeWindow != IntPtr.Zero)
            {
                string activeWindowClass = GetWindowClassName(activeWindow);
                Console.WriteLine($"[DEBUG] Active window class: {activeWindowClass}");
                
                if (!string.IsNullOrEmpty(activeWindowClass) && IsInputControlClass(activeWindowClass))
                {
                    Console.WriteLine($"[DEBUG] Active window is input control: {activeWindowClass}");
                    return true;
                }
            }
            
            // Try GetForegroundWindow as well
            IntPtr foregroundWindow = GetForegroundWindow();
            Console.WriteLine($"[DEBUG] Foreground window: {foregroundWindow}");
            
            if (foregroundWindow != IntPtr.Zero && foregroundWindow != activeWindow)
            {
                string foregroundWindowClass = GetWindowClassName(foregroundWindow);
                Console.WriteLine($"[DEBUG] Foreground window class: {foregroundWindowClass}");
                
                if (!string.IsNullOrEmpty(foregroundWindowClass) && IsInputControlClass(foregroundWindowClass))
                {
                    Console.WriteLine($"[DEBUG] Foreground window is input control: {foregroundWindowClass}");
                    return true;
                }
            }
            
            return false;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DEBUG] Error in simple approach: {ex.Message}");
            return false;
        }
    }
    
    public static bool IsInputControlFocused(IntPtr windowHandle)
    {
        try
        {
            Console.WriteLine($"[DEBUG] Checking input focus for window: {windowHandle}");
            
            // Try the simpler approach first
            bool simpleResult = IsInputControlFocusedSimple();
            Console.WriteLine($"[DEBUG] Simple approach result: {simpleResult}");
            if (simpleResult) return true;
 
            uint windowThreadId = GetWindowThreadProcessId(windowHandle, out _);
            uint currentThreadId = GetCurrentThreadId();
            
            Console.WriteLine($"[DEBUG] Window thread ID: {windowThreadId}, Current thread ID: {currentThreadId}");
            
            // Try a simpler approach first - just get the focused window directly
            IntPtr focusedWindow = GetFocus();
            Console.WriteLine($"[DEBUG] GetFocus() returned: {focusedWindow}");
            
            if (focusedWindow != IntPtr.Zero)
            {
                string className = GetWindowClassName(focusedWindow);
                Console.WriteLine($"[DEBUG] Focused window class: {className}");
                if (!string.IsNullOrEmpty(className) && IsInputControlClass(className))
                {
                    Console.WriteLine($"[DEBUG] Found input control via GetFocus(): {className}");
                    return true;
                }
            }
            
            // If GetFocus() doesn't work, try the GUI thread info approach
            // Attach to the window's thread to get its focus information
            bool attached = false;
            if (windowThreadId != currentThreadId)
            {
                attached = AttachThreadInput(currentThreadId, windowThreadId, true);
                Console.WriteLine($"[DEBUG] AttachThreadInput result: {attached}");
            }
            
            try
            {
                // Get GUI thread info to find the focused control
                GUITHREADINFO guiInfo = new GUITHREADINFO();
                guiInfo.cbSize = Marshal.SizeOf(guiInfo);
                
                bool guiInfoResult = GetGUIThreadInfo(windowThreadId, out guiInfo);
                Console.WriteLine($"[DEBUG] GetGUIThreadInfo result: {guiInfoResult}");
                
                if (guiInfoResult)
                {
                    Console.WriteLine($"[DEBUG] GUI Info - Active: {guiInfo.hwndActive}, Focus: {guiInfo.hwndFocus}");
                    
                    if (guiInfo.hwndFocus != IntPtr.Zero)
                    {
                        string className = GetWindowClassName(guiInfo.hwndFocus);
                        Console.WriteLine($"[DEBUG] Focused control class: {className}");
                        if (!string.IsNullOrEmpty(className))
                        {
                            bool isInputClass = IsInputControlClass(className);
                            Console.WriteLine($"[DEBUG] Is input control class: {isInputClass}");
                            return isInputClass;
                        }
                    }
                }
            }
            finally
            {
                // Detach from the thread
                if (attached)
                {
                    AttachThreadInput(currentThreadId, windowThreadId, false);
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DEBUG] Error checking input focus: {ex.Message}");
            Console.WriteLine($"[DEBUG] Stack trace: {ex.StackTrace}");
        }
        
        Console.WriteLine($"[DEBUG] No input control found, returning false");
        return false;
    }
    
    private static bool IsInputControlClass(string className)
    {
        Console.WriteLine($"[DEBUG] Checking if class '{className}' is an input control");
        
        // Common input control class names
        string[] inputClasses = {
            "Edit",           // Standard text box
            "RichEdit",       // Rich text editor
            "RichEdit20A",    // Rich text editor (ANSI)
            "RichEdit20W",    // Rich text editor (Unicode)
            "RichEdit50W",    // Rich text editor (newer version)
            "ComboBox",       // Combo box (when editable)
            "ComboLBox",      // Combo box list
            "RICHEDIT_CLASS", // Rich edit control
            "TMemo",          // Delphi memo control
            "TEdit",          // Delphi edit control
            "TComboBox",      // Delphi combo box
            "INPUT",          // HTML input (for web-based UIs)
            "TEXTAREA",       // HTML textarea
         //   "Chrome_WidgetWin_1", // Chrome/Chromium input controls
          //  "Chrome_WidgetWin_0", // Chrome/Chromium windows
            "CefBrowserWindow", // CEF (Chromium Embedded Framework)
            "WebView2",       // Microsoft WebView2
            "WebViewHost",    // WebView host
            "WebBrowser",     // Web browser control
            "Internet Explorer_Server", // IE control
            "TabWindowClass", // Tab control
            "msctls_updown32", // Spin control
            "SysTreeView32",  // Tree view (sometimes editable)
            "SysListView32",  // List view (sometimes editable)
            "ToolbarWindow32", // Toolbar (sometimes has input)
            "Static",         // Static text (sometimes editable)
            "Button"          // Button (sometimes input-like)
        };
        
        foreach (string inputClass in inputClasses)
        {
            if (className.Equals(inputClass, StringComparison.OrdinalIgnoreCase) ||
                className.Contains(inputClass, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"[DEBUG] Match found: '{className}' matches '{inputClass}'");
                return true;
            }
        }
        
        Console.WriteLine($"[DEBUG] No match found for class '{className}'");
        return false;
    }
}