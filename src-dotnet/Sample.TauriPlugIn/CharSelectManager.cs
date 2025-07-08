using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using Iced.Intel;

public class CharSelectManager
{  

        
        public enum eRace : byte
        {
            Unknown = 0,
            Briton = 1,
            Avalonian = 2,
            Highlander = 3,
            Saracen = 4,
            Norseman = 5,
            Troll = 6,
            Dwarf = 7,
            Kobold = 8,
            Celt = 9,
            Firbolg = 10,
            Elf = 11,
            Lurikeen = 12,
            Inconnu = 13,
            Valkyn = 14,
            Sylvan = 15,
            HalfOgre = 16,
            Frostalf = 17,
            Shar = 18,
            AlbionMinotaur = 19,
            MidgardMinotaur = 20,
            HiberniaMinotaur = 21,
            Korazh = 19,
            Deifrang = 20,
            Graoch = 21,
            _Last = 22
        }

        // Windows API declarations
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int dwSize, out int lpNumberOfBytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int nSize, out int lpNumberOfBytesWritten);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool VirtualProtectEx(IntPtr hProcess, IntPtr lpAddress, UIntPtr dwSize, uint flNewProtect, out uint lpflOldProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr hObject);

        [DllImport("psapi.dll", SetLastError = true)]
        static extern bool EnumProcessModules(IntPtr hProcess, [Out] IntPtr[] lphModule, uint cb, out uint lpcbNeeded);

        [DllImport("psapi.dll", CharSet = CharSet.Auto)]
        static extern uint GetModuleFileNameEx(IntPtr hProcess, IntPtr hModule, [Out] System.Text.StringBuilder lpBaseName, uint nSize);

        [DllImport("psapi.dll", SetLastError = true)]
        static extern bool GetModuleInformation(IntPtr hProcess, IntPtr hModule, out MODULEINFO lpmodinfo, uint cb);

        [StructLayout(LayoutKind.Sequential)]
        public struct MODULEINFO
        {
            public IntPtr lpBaseOfDll;
            public uint SizeOfImage;
            public IntPtr EntryPoint;
        }

        const uint PROCESS_QUERY_INFORMATION = 0x0400;
        const uint PROCESS_VM_READ = 0x0010;
        const uint PROCESS_VM_WRITE = 0x0020;
        const uint PROCESS_VM_OPERATION = 0x0008;
        const uint PAGE_EXECUTE_READWRITE = 0x40;

    public  static void Inject()
    { 
        Console.WriteLine("Injecting CharSelect");
        var movZeroInstruction = CreateMovInstruction(0); // mov [ebp-14], 0
        var movEsiInstruction = CreateMovFromEsiInstruction();
        bool success1 = ModifyInstruction("1B2BA7", movZeroInstruction, "Setting race to 0"); //REMOVE THIS, kobold sm

        bool success2 = ModifyInstruction("1B2612", movZeroInstruction, "Setting race to 0"); //thane frostalf
        bool success3 = ModifyInstruction("1B2638", movZeroInstruction, "Setting race to 0"); //thane valkyn


        bool success4 = ModifyInstruction("1B28BE", movZeroInstruction, "Setting race to 0"); //zerker kobold  VERIFEID

        bool success5 = ModifyInstruction("1B2BBA", movZeroInstruction, "Setting race to 0"); //SM frostalf 

        bool success6 = ModifyInstruction("1B2C76", movZeroInstruction, "Setting race to 0"); //rm frostalf 

        bool success7 = ModifyInstruction("1B2DE1", movZeroInstruction, "Setting race to 0"); //healer frostalf 

        bool success8 = ModifyInstruction("1B2EAE", movZeroInstruction, "Setting race to 0"); //SB frostalf 

        bool success9 = ModifyInstruction("1B2F7B", movZeroInstruction, "Setting race to 0"); //hunter frostalf 

        bool success10 = ModifyInstruction("1B3042", movZeroInstruction, "Setting race to 0"); //bd frostalf 

        bool success11 = ModifyInstruction("1B3102", movZeroInstruction, "Setting race to 0"); //SHAM frostalf  
        bool success12 = ModifyInstruction("1B30CD", movEsiInstruction, "Setting race to 0"); //SHAM DWARF  
        Console.WriteLine("Injecting CharSelect done");

    }
    static byte[] CreateMovInstruction(int value = 0)
{
    // Create instruction: mov [ebp-14], value
    // This translates to: mov dword ptr [ebp-0x0E], value
    
    // Using manual encoding for: C7 45 F2 [value bytes]
    // C7 = mov r/m32, imm32
    // 45 = ModR/M byte: [ebp + disp8]
    // F2 = displacement -14 (0x100 - 0x0E = 0xF2)
    
    byte[] instruction = new byte[7];
    instruction[0] = 0xC7; // mov r/m32, imm32
    instruction[1] = 0x45; // ModR/M byte: [ebp + disp8]
    instruction[2] = 0xF2; // displacement -14
    
    // Little-endian encoding of the value
    byte[] valueBytes = BitConverter.GetBytes(value);
    Array.Copy(valueBytes, 0, instruction, 3, 4);
    
    return instruction;
}

static byte[] CreateMovFromEsiInstruction()
{
    // Create instruction: mov [ebp-14], esi
    // This translates to: mov dword ptr [ebp-0x0E], esi

    // Using manual encoding for: 89 75 F2
    // 89 = mov r/m32, r32 (move register to memory)
    // 75 = ModR/M byte: ESI to [ebp + disp8]
    // F2 = displacement -14 (0x100 - 0x0E = 0xF2)

    return new byte[] { 0x89, 0x75, 0xEC }; // 0xF2 };
}

static ProcessModuleInfo processInfo = null;
static bool ModifyInstruction(string hexOffset, byte[] newInstruction, string description, string moduleName = "game1127.dll")
{
    Console.WriteLine($"Target: {moduleName}+{hexOffset}");
    Console.WriteLine($"Description: {description}");
    Console.WriteLine($"New instruction bytes: {BitConverter.ToString(newInstruction)}\n");

    try
    {
        // Parse hex offset
        if (!long.TryParse(hexOffset, System.Globalization.NumberStyles.HexNumber, null, out long offset))
        {
            Console.WriteLine($"❌ Invalid hex offset: {hexOffset}");
            return false;
        }

        // Find the process containing the module
        if (processInfo == null)
        {
            processInfo = FindProcessWithModule(moduleName);
        }
        if (processInfo == null)
        {
            Console.WriteLine($"❌ Could not find a process with {moduleName} module!");
            Console.WriteLine("Make sure the game is running.");
            return false;
        }

        Console.WriteLine($"Found process: {processInfo.ProcessName} (PID: {processInfo.ProcessId})");
        Console.WriteLine($"Module base address: 0x{processInfo.ModuleBaseAddress:X8}");

        // Calculate target address: base + offset
        IntPtr targetAddress = new IntPtr(processInfo.ModuleBaseAddress.ToInt64() + offset);
        Console.WriteLine($"Target address: 0x{targetAddress:X8}");

        // Open process handle with write permissions
        IntPtr processHandle = OpenProcess(
            PROCESS_QUERY_INFORMATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_VM_OPERATION, 
            false, 
            processInfo.ProcessId
        );

        if (processHandle == IntPtr.Zero)
        {
            Console.WriteLine("❌ Failed to open process handle with write permissions!");
            Console.WriteLine("Try running as Administrator.");
            return false;
        }

        try
        {
            // Read current instruction at target address
            Console.WriteLine("Reading current instruction...");
            byte[] currentBytes = new byte[16];
            int bytesRead;
            
            if (!ReadProcessMemory(processHandle, targetAddress, currentBytes, currentBytes.Length, out bytesRead))
            {
                Console.WriteLine("❌ Failed to read current instruction!");
                return false;
            }

            Console.WriteLine($"Current bytes: {BitConverter.ToString(currentBytes, 0, Math.Min(bytesRead, newInstruction.Length))}");

            // Disassemble current instruction
            var decoder = Decoder.Create(32, new ByteArrayCodeReader(currentBytes), (ulong)targetAddress.ToInt64());
            decoder.Decode(out var currentInstruction);
            
            var formatter = new NasmFormatter();
            var output = new StringOutput();
            formatter.Format(currentInstruction, output);
            Console.WriteLine($"Current instruction: {output.ToStringAndReset()}");

            // Change memory protection to allow writing
            Console.WriteLine("Changing memory protection...");
            uint oldProtect;
            if (!VirtualProtectEx(processHandle, targetAddress, (UIntPtr)newInstruction.Length, PAGE_EXECUTE_READWRITE, out oldProtect))
            {
                Console.WriteLine("❌ Failed to change memory protection!");
                return false;
            }

            // Write the new instruction
            Console.WriteLine("Writing new instruction...");
            int bytesWritten;
            if (!WriteProcessMemory(processHandle, targetAddress, newInstruction, newInstruction.Length, out bytesWritten))
            {
                Console.WriteLine("❌ Failed to write new instruction!");
                return false;
            }

            Console.WriteLine($"Successfully wrote {bytesWritten} bytes");

            // Restore original memory protection
            uint tempProtect;
            VirtualProtectEx(processHandle, targetAddress, (UIntPtr)newInstruction.Length, oldProtect, out tempProtect);

            // Verify the write by reading back
            Console.WriteLine("Verifying write...");
            byte[] verifyBytes = new byte[newInstruction.Length];
            if (ReadProcessMemory(processHandle, targetAddress, verifyBytes, verifyBytes.Length, out bytesRead))
            {
                // Disassemble the new instruction
                var verifyDecoder = Decoder.Create(32, new ByteArrayCodeReader(verifyBytes), (ulong)targetAddress.ToInt64());
                verifyDecoder.Decode(out var verifyInstruction);
                formatter.Format(verifyInstruction, output);
                Console.WriteLine($"New instruction: {output.ToStringAndReset()}");

                if (System.Linq.Enumerable.SequenceEqual(newInstruction, verifyBytes))
                {
                    Console.WriteLine("✅ Instruction successfully modified!");
                    return true;
                }
                else
                {
                    Console.WriteLine("❌ Written bytes don't match expected bytes!");
                    return false;
                }
            }
            else
            {
                Console.WriteLine("⚠️ Could not verify write, but write operation completed.");
                return true; // Assume success if we can't verify
            }
        }
        finally
        {
            CloseHandle(processHandle);
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"❌ Error: {ex.Message}");
        return false;
    }
}



static ProcessModuleInfo FindProcessWithModule(string moduleName)
{
    Process[] processes = Process.GetProcesses();
    
    foreach (Process process in processes)
    {
        try
        {
            IntPtr processHandle = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, process.Id);
            if (processHandle == IntPtr.Zero)
                continue;

            try
            {
                // Get modules
                IntPtr[] moduleHandles = new IntPtr[1024];
                uint bytesNeeded;
                
                if (EnumProcessModules(processHandle, moduleHandles, (uint)(moduleHandles.Length * IntPtr.Size), out bytesNeeded))
                {
                    int moduleCount = (int)(bytesNeeded / IntPtr.Size);
                    
                    for (int i = 0; i < moduleCount; i++)
                    {
                        System.Text.StringBuilder moduleFileName = new System.Text.StringBuilder(1024);
                        if (GetModuleFileNameEx(processHandle, moduleHandles[i], moduleFileName, (uint)moduleFileName.Capacity) > 0)
                        {
                            if (moduleFileName.ToString().EndsWith(moduleName, StringComparison.OrdinalIgnoreCase))
                            {
                                // Get module information
                                MODULEINFO moduleInfo;
                                if (GetModuleInformation(processHandle, moduleHandles[i], out moduleInfo, (uint)Marshal.SizeOf(typeof(MODULEINFO))))
                                {
                                    return new ProcessModuleInfo
                                    {
                                        ProcessId = process.Id,
                                        ProcessName = process.ProcessName,
                                        ModuleBaseAddress = moduleInfo.lpBaseOfDll,
                                        ModuleSize = moduleInfo.SizeOfImage
                                    };
                                }
                            }
                        }
                    }
                }
            }
            finally
            {
                CloseHandle(processHandle);
            }
        }
        catch
        {
            // Continue to next process
        }
    }

    return null;
}

public class ProcessModuleInfo
{
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public IntPtr ModuleBaseAddress { get; set; }
    public uint ModuleSize { get; set; }
}
}
