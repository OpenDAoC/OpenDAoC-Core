import koffi from "koffi";
import type {
  NativeHandle,
  ProcessModule,
  Win32Api,
  WindowRect,
} from "./win32-types.ts";
import { Win32Error } from "./win32-types.ts";

const PAGE_EXECUTE_READWRITE = 0x40;
const PAGE_READWRITE = 0x04;
const MEM_COMMIT = 0x1000;
const MEM_RESERVE = 0x2000;
const LIST_MODULES_32BIT = 0x01;
const TOKEN_QUERY = 0x0008;
const TOKEN_ADJUST_PRIVILEGES = 0x0020;
const SE_PRIVILEGE_ENABLED = 0x0002;
const ERROR_NOT_ALL_ASSIGNED = 1300;
const GWL_EXSTYLE = -20;
const WS_EX_TRANSPARENT = 0x20n;
const SWP_NOSIZE = 0x0001;
const SWP_NOMOVE = 0x0002;
const SWP_NOZORDER = 0x0004;
const SWP_NOACTIVATE = 0x0010;
const SWP_SHOWWINDOW = 0x0040;
let sharedApi: Win32Api | undefined;

function asBigInt(value: number | bigint): bigint {
  return typeof value === "bigint" ? value : BigInt(value);
}

export function createKoffiWin32Api(): Win32Api {
  if (process.platform !== "win32")
    throw new Error("The Koffi Win32 adapter can only be created on Windows.");
  if (sharedApi) return sharedApi;

  const kernel32 = koffi.load("kernel32.dll");
  const advapi32 = koffi.load("advapi32.dll");
  const psapi = koffi.load("psapi.dll");
  const user32 = koffi.load("user32.dll");
  const dwmapi = koffi.load("dwmapi.dll");
  const HANDLE = koffi.pointer("HANDLE", koffi.opaque());
  const HWND = koffi.alias("HWND", HANDLE);
  const RECT = koffi.struct("BT_LAUNCHER_RECT", {
    left: "int32_t",
    top: "int32_t",
    right: "int32_t",
    bottom: "int32_t",
  });
  const MEMORY_BASIC_INFORMATION = koffi.struct("BT_MEMORY_BASIC_INFORMATION", {
    BaseAddress: "uintptr_t",
    AllocationBase: "uintptr_t",
    AllocationProtect: "uint32_t",
    PartitionId: "uint16_t",
    RegionSize: "uintptr_t",
    State: "uint32_t",
    Protect: "uint32_t",
    Type: "uint32_t",
  });
  const STARTUPINFO = koffi.struct("BT_STARTUPINFO", {
    cb: "uint32_t",
    lpReserved: "uintptr_t",
    lpDesktop: "uintptr_t",
    lpTitle: "uintptr_t",
    dwX: "uint32_t",
    dwY: "uint32_t",
    dwXSize: "uint32_t",
    dwYSize: "uint32_t",
    dwXCountChars: "uint32_t",
    dwYCountChars: "uint32_t",
    dwFillAttribute: "uint32_t",
    dwFlags: "uint32_t",
    wShowWindow: "uint16_t",
    cbReserved2: "uint16_t",
    lpReserved2: "uintptr_t",
    hStdInput: "uintptr_t",
    hStdOutput: "uintptr_t",
    hStdError: "uintptr_t",
  });
  const PROCESS_INFORMATION = koffi.struct("BT_PROCESS_INFORMATION", {
    hProcess: "uintptr_t",
    hThread: "uintptr_t",
    dwProcessId: "uint32_t",
    dwThreadId: "uint32_t",
  });
  const LUID = koffi.struct("BT_LUID", {
    LowPart: "uint32_t",
    HighPart: "int32_t",
  });
  const LUID_AND_ATTRIBUTES = koffi.struct("BT_LUID_AND_ATTRIBUTES", {
    Luid: LUID,
    Attributes: "uint32_t",
  });
  const TOKEN_PRIVILEGES = koffi.struct("BT_TOKEN_PRIVILEGES", {
    PrivilegeCount: "uint32_t",
    Privileges: LUID_AND_ATTRIBUTES,
  });
  const EnumWindowsCallback = koffi.proto(
    "__stdcall",
    "BT_ENUM_WINDOWS_CALLBACK",
    "int32_t",
    [HWND, "intptr_t"],
  );
  const EnumChildWindowsCallback = koffi.proto(
    "__stdcall",
    "BT_ENUM_CHILD_WINDOWS_CALLBACK",
    "int32_t",
    [HWND, "intptr_t"],
  );
  const OpenProcess = kernel32.func("__stdcall", "OpenProcess", HANDLE, [
    "uint32_t",
    "int32_t",
    "uint32_t",
  ]);
  const CloseHandle = kernel32.func("__stdcall", "CloseHandle", "int32_t", [
    HANDLE,
  ]);
  const GetLastError = kernel32.func(
    "__stdcall",
    "GetLastError",
    "uint32_t",
    [],
  );
  const GetCurrentProcess = kernel32.func(
    "__stdcall",
    "GetCurrentProcess",
    HANDLE,
    [],
  );
  const GetCurrentThreadId = kernel32.func(
    "__stdcall",
    "GetCurrentThreadId",
    "uint32_t",
    [],
  );
  const OpenProcessToken = advapi32.func(
    "__stdcall",
    "OpenProcessToken",
    "int32_t",
    [HANDLE, "uint32_t", koffi.out(koffi.pointer(HANDLE))],
  );
  const LookupPrivilegeValueW = advapi32.func(
    "__stdcall",
    "LookupPrivilegeValueW",
    "int32_t",
    ["str16", "str16", koffi.out(koffi.pointer(LUID))],
  );
  const AdjustTokenPrivileges = advapi32.func(
    "__stdcall",
    "AdjustTokenPrivileges",
    "int32_t",
    [
      HANDLE,
      "int32_t",
      koffi.pointer(TOKEN_PRIVILEGES),
      "uint32_t",
      "uintptr_t",
      "uintptr_t",
    ],
  );
  const ReadProcessMemory = kernel32.func(
    "__stdcall",
    "ReadProcessMemory",
    "int32_t",
    [
      HANDLE,
      "uintptr_t",
      koffi.out(koffi.pointer("uint8_t")),
      "uintptr_t",
      koffi.out(koffi.pointer("uintptr_t")),
    ],
  );
  const WriteProcessMemory = kernel32.func(
    "__stdcall",
    "WriteProcessMemory",
    "int32_t",
    [
      HANDLE,
      "uintptr_t",
      koffi.pointer("uint8_t"),
      "uintptr_t",
      koffi.out(koffi.pointer("uintptr_t")),
    ],
  );
  const FlushInstructionCache = kernel32.func(
    "__stdcall",
    "FlushInstructionCache",
    "int32_t",
    [HANDLE, "uintptr_t", "uintptr_t"],
  );
  const VirtualProtectEx = kernel32.func(
    "__stdcall",
    "VirtualProtectEx",
    "int32_t",
    [
      HANDLE,
      "uintptr_t",
      "uintptr_t",
      "uint32_t",
      koffi.out(koffi.pointer("uint32_t")),
    ],
  );
  const VirtualQueryEx = kernel32.func(
    "__stdcall",
    "VirtualQueryEx",
    "uintptr_t",
    [
      HANDLE,
      "uintptr_t",
      koffi.out(koffi.pointer(MEMORY_BASIC_INFORMATION)),
      "uintptr_t",
    ],
  );
  const VirtualAllocEx = kernel32.func(
    "__stdcall",
    "VirtualAllocEx",
    "uintptr_t",
    [HANDLE, "uintptr_t", "uintptr_t", "uint32_t", "uint32_t"],
  );
  const CreateProcessW = kernel32.func(
    "__stdcall",
    "CreateProcessW",
    "int32_t",
    [
      "str16",
      koffi.inout(koffi.pointer("uint16_t")),
      "uintptr_t",
      "uintptr_t",
      "int32_t",
      "uint32_t",
      koffi.pointer("void"),
      "str16",
      koffi.inout(koffi.pointer(STARTUPINFO)),
      koffi.out(koffi.pointer(PROCESS_INFORMATION)),
    ],
  );
  const ResumeThread = kernel32.func("__stdcall", "ResumeThread", "uint32_t", [
    HANDLE,
  ]);
  const WaitForSingleObject = kernel32.func(
    "__stdcall",
    "WaitForSingleObject",
    "uint32_t",
    [HANDLE, "uint32_t"],
  );
  const GetExitCodeProcess = kernel32.func(
    "__stdcall",
    "GetExitCodeProcess",
    "int32_t",
    [HANDLE, koffi.out(koffi.pointer("uint32_t"))],
  );
  const TerminateProcess = kernel32.func(
    "__stdcall",
    "TerminateProcess",
    "int32_t",
    [HANDLE, "uint32_t"],
  );
  const EnumProcessModulesEx = psapi.func(
    "__stdcall",
    "EnumProcessModulesEx",
    "int32_t",
    [
      HANDLE,
      koffi.out(koffi.pointer("uint8_t")),
      "uint32_t",
      koffi.out(koffi.pointer("uint32_t")),
      "uint32_t",
    ],
  );
  const GetModuleBaseNameW = psapi.func(
    "__stdcall",
    "GetModuleBaseNameW",
    "uint32_t",
    [HANDLE, "uintptr_t", koffi.out(koffi.pointer("uint16_t")), "uint32_t"],
  );
  const GetForegroundWindow = user32.func(
    "__stdcall",
    "GetForegroundWindow",
    HWND,
    [],
  );
  const GetWindowThreadProcessId = user32.func(
    "__stdcall",
    "GetWindowThreadProcessId",
    "uint32_t",
    [HWND, koffi.out(koffi.pointer("uint32_t"))],
  );
  const EnumWindows = user32.func("__stdcall", "EnumWindows", "int32_t", [
    koffi.pointer(EnumWindowsCallback),
    "intptr_t",
  ]);
  const EnumChildWindows = user32.func(
    "__stdcall",
    "EnumChildWindows",
    "int32_t",
    [HWND, koffi.pointer(EnumChildWindowsCallback), "intptr_t"],
  );
  const IsWindowVisible = user32.func(
    "__stdcall",
    "IsWindowVisible",
    "int32_t",
    [HWND],
  );
  const SetForegroundWindow = user32.func(
    "__stdcall",
    "SetForegroundWindow",
    "int32_t",
    [HWND],
  );
  const AttachThreadInput = user32.func(
    "__stdcall",
    "AttachThreadInput",
    "int32_t",
    ["uint32_t", "uint32_t", "int32_t"],
  );
  const GetWindowRect = user32.func("__stdcall", "GetWindowRect", "int32_t", [
    HWND,
    koffi.out(koffi.pointer(RECT)),
  ]);
  const GetWindowLongPtrW = user32.func(
    "__stdcall",
    "GetWindowLongPtrW",
    "intptr_t",
    [HWND, "int32_t"],
  );
  const SetWindowLongPtrW = user32.func(
    "__stdcall",
    "SetWindowLongPtrW",
    "intptr_t",
    [HWND, "int32_t", "intptr_t"],
  );
  const SetWindowPos = user32.func("__stdcall", "SetWindowPos", "int32_t", [
    HWND,
    HWND,
    "int32_t",
    "int32_t",
    "int32_t",
    "int32_t",
    "uint32_t",
  ]);
  const DwmSetWindowAttribute = dwmapi.func(
    "__stdcall",
    "DwmSetWindowAttribute",
    "int32_t",
    [HWND, "uint32_t", koffi.pointer("void"), "uint32_t"],
  );
  const GetAsyncKeyState = user32.func(
    "__stdcall",
    "GetAsyncKeyState",
    "int16_t",
    ["int32_t"],
  );
  const ReleaseCapture = user32.func(
    "__stdcall",
    "ReleaseCapture",
    "int32_t",
    [],
  );
  const SendMessageW = user32.func("__stdcall", "SendMessageW", "intptr_t", [
    HWND,
    "uint32_t",
    "uintptr_t",
    "intptr_t",
  ]);
  const SetWindowTextW = user32.func("__stdcall", "SetWindowTextW", "int32_t", [
    HWND,
    "str16",
  ]);
  const LoadImageW = user32.func("__stdcall", "LoadImageW", HANDLE, [
    HANDLE,
    "str16",
    "uint32_t",
    "int32_t",
    "int32_t",
    "uint32_t",
  ]);
  const SetClassLongPtrW = user32.func(
    "__stdcall",
    "SetClassLongPtrW",
    "intptr_t",
    [HWND, "int32_t", "intptr_t"],
  );
  const retainedIcons: NativeHandle[] = [];

  const failure = (operation: string) =>
    new Win32Error(operation, GetLastError());
  const rawAddress = (value: NativeHandle): bigint => koffi.address(value);
  const requireHandle = (
    value: NativeHandle,
    operation: string,
  ): NativeHandle => {
    if (value == null || rawAddress(value) === 0n) throw failure(operation);
    return value;
  };
  const pointerBytes = koffi.sizeof("uintptr_t");

  // Use SeDebugPrivilege when Windows grants it. The launcher normally runs at
  // the signed-in user's integrity level, so operations against a game owned
  // by another administrator may still be denied and must fail closed.
  const enableDebugPrivilege = (): boolean => {
    const token: NativeHandle[] = [null];
    if (
      !OpenProcessToken(
        GetCurrentProcess(),
        TOKEN_QUERY | TOKEN_ADJUST_PRIVILEGES,
        token,
      ) ||
      token[0] == null
    )
      return false;

    try {
      const luid = { LowPart: 0, HighPart: 0 };
      if (!LookupPrivilegeValueW(null, "SeDebugPrivilege", luid)) return false;
      if (
        !AdjustTokenPrivileges(
          token[0],
          0,
          {
            PrivilegeCount: 1,
            Privileges: { Luid: luid, Attributes: SE_PRIVILEGE_ENABLED },
          },
          0,
          0n,
          0n,
        )
      )
        return false;
      return GetLastError() !== ERROR_NOT_ALL_ASSIGNED;
    } finally {
      CloseHandle(token[0]);
    }
  };

  enableDebugPrivilege();

  const api: Win32Api = {
    openProcess(pid, access) {
      return requireHandle(OpenProcess(access, 0, pid), "OpenProcess");
    },
    closeHandle(handle) {
      if (!CloseHandle(handle)) throw failure("CloseHandle");
    },
    readProcessMemory(handle, address, length) {
      const output = Buffer.alloc(length);
      const bytesRead: (number | bigint)[] = [0];
      if (!ReadProcessMemory(handle, address, output, length, bytesRead))
        throw failure(`ReadProcessMemory(0x${address.toString(16)})`);
      if (asBigInt(bytesRead[0]) !== BigInt(length))
        throw new Error(
          `ReadProcessMemory short read at 0x${address.toString(16)}: ${bytesRead[0]}/${length}.`,
        );
      return output;
    },
    writeProcessMemory(handle, address, bytes) {
      const bytesWritten: (number | bigint)[] = [0];
      if (
        !WriteProcessMemory(
          handle,
          address,
          Buffer.from(bytes),
          bytes.length,
          bytesWritten,
        )
      )
        throw failure(`WriteProcessMemory(0x${address.toString(16)})`);
      if (asBigInt(bytesWritten[0]) !== BigInt(bytes.length))
        throw new Error(
          `WriteProcessMemory short write at 0x${address.toString(16)}: ${bytesWritten[0]}/${bytes.length}.`,
        );
      if (!FlushInstructionCache(handle, address, bytes.length))
        throw failure("FlushInstructionCache");
    },
    withWritableMemory(handle, address, length, action) {
      const oldProtection: number[] = [0];
      if (
        !VirtualProtectEx(
          handle,
          address,
          length,
          PAGE_EXECUTE_READWRITE,
          oldProtection,
        )
      )
        throw failure(`VirtualProtectEx(0x${address.toString(16)})`);
      try {
        return action();
      } finally {
        const ignored: number[] = [0];
        if (
          !VirtualProtectEx(handle, address, length, oldProtection[0], ignored)
        )
          throw failure(`VirtualProtectEx restore(0x${address.toString(16)})`);
      }
    },
    enumerateModules(pid) {
      const access = 0x0400 | 0x0010;
      const handle = api.openProcess(pid, access);
      try {
        let capacity = 256;
        for (;;) {
          const buffer = Buffer.alloc(capacity * pointerBytes);
          const needed: number[] = [0];
          if (
            !EnumProcessModulesEx(
              handle,
              buffer,
              buffer.length,
              needed,
              LIST_MODULES_32BIT,
            )
          )
            throw failure("EnumProcessModulesEx");
          const count = Math.ceil(needed[0] / pointerBytes);
          if (count > capacity) {
            capacity = count;
            continue;
          }
          const modules: ProcessModule[] = [];
          for (let index = 0; index < count; index++) {
            const offset = index * pointerBytes;
            const baseAddress =
              pointerBytes === 8
                ? buffer.readBigUInt64LE(offset)
                : BigInt(buffer.readUInt32LE(offset));
            const nameBuffer = Buffer.alloc(512);
            const nameLength = GetModuleBaseNameW(
              handle,
              baseAddress,
              nameBuffer,
              256,
            );
            if (nameLength > 0)
              modules.push({
                name: nameBuffer
                  .subarray(0, nameLength * 2)
                  .toString("utf16le"),
                baseAddress,
              });
          }
          return modules;
        }
      } finally {
        api.closeHandle(handle);
      }
    },
    queryVirtualMemory(handle, address) {
      const info = {
        BaseAddress: 0,
        AllocationBase: 0,
        AllocationProtect: 0,
        PartitionId: 0,
        RegionSize: 0,
        State: 0,
        Protect: 0,
        Type: 0,
      };
      const queried = asBigInt(
        VirtualQueryEx(
          handle,
          address,
          info,
          koffi.sizeof(MEMORY_BASIC_INFORMATION),
        ),
      );
      if (queried === 0n) return null;
      return {
        baseAddress: asBigInt(info.BaseAddress),
        size: asBigInt(info.RegionSize),
        state: info.State,
        protection: info.Protect,
      };
    },
    protectProcessMemory(handle, address, length, protection) {
      const old: number[] = [0];
      if (!VirtualProtectEx(handle, address, length, protection, old))
        throw failure("VirtualProtectEx payload");
    },
    allocateProcessMemory(handle, length, preferredAddress = 0n) {
      const address = asBigInt(
        VirtualAllocEx(
          handle,
          preferredAddress,
          length,
          MEM_COMMIT | MEM_RESERVE,
          PAGE_READWRITE,
        ),
      );
      if (address === 0n) throw failure("VirtualAllocEx");
      return address;
    },
    allocateExecutableProcessMemory(handle, length) {
      const address = asBigInt(
        VirtualAllocEx(
          handle,
          0,
          length,
          MEM_COMMIT | MEM_RESERVE,
          PAGE_EXECUTE_READWRITE,
        ),
      );
      if (address === 0n) throw failure("VirtualAllocEx executable");
      return address;
    },
    createSuspendedProcess(executable, commandLine, cwd, environment) {
      const startup = {
        cb: koffi.sizeof(STARTUPINFO),
        lpReserved: 0,
        lpDesktop: 0,
        lpTitle: 0,
        dwX: 0,
        dwY: 0,
        dwXSize: 0,
        dwYSize: 0,
        dwXCountChars: 0,
        dwYCountChars: 0,
        dwFillAttribute: 0,
        dwFlags: 0,
        wShowWindow: 0,
        cbReserved2: 0,
        lpReserved2: 0,
        hStdInput: 0,
        hStdOutput: 0,
        hStdError: 0,
      };
      const info = { hProcess: 0, hThread: 0, dwProcessId: 0, dwThreadId: 0 };
      const mutableCommand = Buffer.from(`${commandLine}\0`, "utf16le");
      const environmentBlock = environment
        ? Buffer.from(
            `${Object.entries(environment)
              .filter(
                (entry): entry is [string, string] =>
                  typeof entry[1] === "string",
              )
              .sort(([left], [right]) =>
                left.localeCompare(right, undefined, { sensitivity: "base" }),
              )
              .map(([key, value]) => `${key}=${value}`)
              .join("\0")}\0\0`,
            "utf16le",
          )
        : 0;
      if (
        !CreateProcessW(
          executable,
          mutableCommand,
          0,
          0,
          0,
          0x00000004 | (environment ? 0x00000400 : 0),
          environmentBlock,
          cwd,
          startup,
          info,
        )
      )
        throw failure("CreateProcessW(CREATE_SUSPENDED)");
      return {
        processId: info.dwProcessId,
        processHandle: asBigInt(info.hProcess),
        threadHandle: asBigInt(info.hThread),
      };
    },
    resumeThread(thread) {
      if (ResumeThread(thread) === 0xffffffff) throw failure("ResumeThread");
    },
    pollProcessExit(processHandle) {
      const wait = WaitForSingleObject(processHandle, 0);
      if (wait === 0x00000102) return null;
      if (wait !== 0) throw failure("WaitForSingleObject");
      const code: number[] = [0];
      if (!GetExitCodeProcess(processHandle, code))
        throw failure("GetExitCodeProcess");
      return code[0];
    },
    terminateProcess(processHandle, exitCode) {
      if (!TerminateProcess(processHandle, exitCode))
        throw failure("TerminateProcess");
    },
    getForegroundWindow() {
      const hwnd = GetForegroundWindow();
      return hwnd == null || rawAddress(hwnd) === 0n ? null : rawAddress(hwnd);
    },
    getWindowProcessId(hwnd) {
      const pid: number[] = [0];
      if (!GetWindowThreadProcessId(hwnd, pid))
        throw failure("GetWindowThreadProcessId");
      return pid[0];
    },
    findTopLevelWindow(pid) {
      let found: bigint | null = null;
      const callback = koffi.register((hwnd: NativeHandle) => {
        const value = rawAddress(hwnd);
        if (IsWindowVisible(hwnd) && api.getWindowProcessId(value) === pid) {
          found = value;
          return 0;
        }
        return 1;
      }, koffi.pointer(EnumWindowsCallback));
      try {
        EnumWindows(callback, 0);
      } finally {
        koffi.unregister(callback);
      }
      return found;
    },
    setForegroundWindow(hwnd) {
      if (Boolean(SetForegroundWindow(hwnd))) {
        const foreground = GetForegroundWindow();
        if (foreground != null && rawAddress(foreground) === hwnd) return true;
      }

      // Windows may accept SetForegroundWindow but keep the current focus
      // owner when the request happens immediately after a no-activate
      // companion click. Temporarily joining the current and target input
      // queues gives the handoff the same foreground permission as the user
      // gesture that activated the companion.
      const foreground = GetForegroundWindow();
      const currentThread = GetCurrentThreadId();
      const targetProcessId: number[] = [0];
      const targetThread = GetWindowThreadProcessId(hwnd, targetProcessId);
      const foregroundThread =
        foreground == null
          ? 0
          : GetWindowThreadProcessId(foreground, targetProcessId);
      const attachedThreads: number[] = [];
      for (const thread of [foregroundThread, targetThread]) {
        if (
          thread !== 0 &&
          thread !== currentThread &&
          !attachedThreads.includes(thread) &&
          AttachThreadInput(currentThread, thread, 1)
        )
          attachedThreads.push(thread);
      }
      try {
        SetForegroundWindow(hwnd);
      } finally {
        for (const thread of attachedThreads)
          AttachThreadInput(currentThread, thread, 0);
      }
      const afterFallback = GetForegroundWindow();
      return afterFallback != null && rawAddress(afterFallback) === hwnd;
    },
    getWindowRect(hwnd) {
      const rect = { left: 0, top: 0, right: 0, bottom: 0 };
      if (!GetWindowRect(hwnd, rect)) throw failure("GetWindowRect");
      return rect as WindowRect;
    },
    getExtendedWindowStyle(hwnd) {
      return asBigInt(GetWindowLongPtrW(hwnd, GWL_EXSTYLE));
    },
    setExtendedWindowStyle(hwnd, style) {
      SetWindowLongPtrW(hwnd, GWL_EXSTYLE, style);
    },
    clearMouseTransparentChildren(hwnd) {
      const clearChild = (child: NativeHandle): void => {
        const style = asBigInt(GetWindowLongPtrW(child, GWL_EXSTYLE));
        if ((style & WS_EX_TRANSPARENT) !== 0n)
          SetWindowLongPtrW(child, GWL_EXSTYLE, style & ~WS_EX_TRANSPARENT);
      };
      const callback = koffi.register((child: NativeHandle) => {
        clearChild(child);
        return 1;
      }, koffi.pointer(EnumChildWindowsCallback));
      try {
        EnumChildWindows(hwnd, callback, 0);
      } finally {
        koffi.unregister(callback);
      }
    },
    showChildWindowsNoActivate(hwnd) {
      const showChild = (child: NativeHandle): void => {
        // Electron's non-activating top-level widget can hide the Chromium
        // child during a hide/show cycle. Re-show only the child, preserving
        // its bounds and z-order, and never activate the companion.
        SetWindowPos(
          child,
          null,
          0,
          0,
          0,
          0,
          SWP_NOMOVE |
            SWP_NOSIZE |
            SWP_NOZORDER |
            SWP_NOACTIVATE |
            SWP_SHOWWINDOW,
        );
      };
      const callback = koffi.register((child: NativeHandle) => {
        showChild(child);
        return 1;
      }, koffi.pointer(EnumChildWindowsCallback));
      try {
        EnumChildWindows(hwnd, callback, 0);
      } finally {
        koffi.unregister(callback);
      }
    },
    installNoActivateMousePolicy(hwnd) {
      // Temporarily disabled while validating the companion-mode fix without
      // shipping a separate btui_window_policy.dll.
      void hwnd;
    },
    removeNoActivateMousePolicy(hwnd) {
      // Temporarily disabled while validating the companion-mode fix without
      // shipping a separate btui_window_policy.dll.
      void hwnd;
    },
    setWindowPosition(hwnd, rect, noActivate) {
      const flags = SWP_NOZORDER | (noActivate ? SWP_NOACTIVATE : 0);
      if (
        !SetWindowPos(
          hwnd,
          null,
          rect.x,
          rect.y,
          rect.width,
          rect.height,
          flags,
        )
      )
        throw failure("SetWindowPos");
    },
    setWindowTopmost(hwnd, noActivate) {
      const flags = SWP_NOMOVE | SWP_NOSIZE | (noActivate ? SWP_NOACTIVATE : 0);
      // HWND_TOPMOST is the special insert-after value (HWND)-1. Reasserting
      // it with SetWindowPos also moves an already-topmost window to the front
      // of the topmost band, which Electron's setAlwaysOnTop(true) may not do.
      if (!SetWindowPos(hwnd, koffi.as(-1, HWND), 0, 0, 0, 0, flags))
        throw failure("SetWindowPos(HWND_TOPMOST)");
    },
    setWindowBelow(hwnd, insertAfter, noActivate) {
      const flags = SWP_NOMOVE | SWP_NOSIZE | (noActivate ? SWP_NOACTIVATE : 0);
      // Inserting after a topmost window leaves hwnd topmost as well, so the
      // window stays above the game while ending up directly under the one it
      // was placed behind.
      if (!SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, flags))
        throw failure("SetWindowPos(insert after)");
    },
    isShiftPressed() {
      return (GetAsyncKeyState(0x10) & 0x8000) !== 0;
    },
    isLeftButtonPressed() {
      return (GetAsyncKeyState(0x01) & 0x8000) !== 0;
    },
    disableWindowTransitions(hwnd) {
      const disabled = Buffer.allocUnsafe(4);
      disabled.writeInt32LE(1, 0);
      const result = DwmSetWindowAttribute(hwnd, 3, disabled, disabled.length);
      if (result < 0)
        throw new Error(
          `DwmSetWindowAttribute(DWMWA_TRANSITIONS_FORCEDISABLED) failed with HRESULT 0x${(result >>> 0).toString(16)}.`,
        );
    },
    startCaptionDrag(hwnd) {
      // ReleaseCapture can legitimately return zero if Chromium released the
      // capture immediately before this call. WM_NCLBUTTONDOWN remains valid.
      ReleaseCapture();
      SendMessageW(hwnd, 0x00a1, 2, 0);
    },
    setWindowTitle(hwnd, title) {
      if (!SetWindowTextW(hwnd, title)) throw failure("SetWindowTextW");
    },
    setWindowIconFromFile(hwnd, iconPath) {
      const icon = requireHandle(
        LoadImageW(null, iconPath, 1, 0, 0, 0x0010 | 0x0040),
        "LoadImageW",
      );
      const address = rawAddress(icon);
      SendMessageW(hwnd, 0x0080, 1, address);
      SendMessageW(hwnd, 0x0080, 0, address);
      SetClassLongPtrW(hwnd, -14, address);
      SetClassLongPtrW(hwnd, -34, address);
      retainedIcons.push(icon);
    },
  };
  sharedApi = api;
  return api;
}
