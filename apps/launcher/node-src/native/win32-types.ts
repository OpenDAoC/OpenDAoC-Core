export type NativeHandle = unknown;

export class Win32Error extends Error {
  public readonly operation: string;
  public readonly win32Code: number;

  public constructor(operation: string, win32Code: number) {
    super(`${operation} failed with Win32 error ${win32Code}.`);
    this.name = "Win32Error";
    this.operation = operation;
    this.win32Code = win32Code;
  }
}

export function isWin32Error(
  error: unknown,
  win32Code: number,
): error is Win32Error {
  return error instanceof Win32Error && error.win32Code === win32Code;
}

export interface WindowRect {
  left: number;
  top: number;
  right: number;
  bottom: number;
}

export interface ProcessModule {
  name: string;
  baseAddress: bigint;
}

export interface VirtualMemoryRegion {
  baseAddress: bigint;
  size: bigint;
  state: number;
  protection: number;
}
export interface SuspendedProcess {
  processId: number;
  processHandle: NativeHandle;
  threadHandle: NativeHandle;
}

/** Narrow seam around Win32. Tests implement this without loading any DLLs. */
export interface Win32Api {
  openProcess(pid: number, access: number): NativeHandle;
  closeHandle(handle: NativeHandle): void;
  readProcessMemory(
    handle: NativeHandle,
    address: bigint,
    length: number,
  ): Buffer;
  writeProcessMemory(
    handle: NativeHandle,
    address: bigint,
    bytes: Uint8Array,
  ): void;
  withWritableMemory<T>(
    handle: NativeHandle,
    address: bigint,
    length: number,
    action: () => T,
  ): T;
  enumerateModules(pid: number): ProcessModule[];
  queryVirtualMemory(
    handle: NativeHandle,
    address: bigint,
  ): VirtualMemoryRegion | null;
  allocateProcessMemory(
    handle: NativeHandle,
    length: number,
    address?: bigint,
  ): bigint;
  protectProcessMemory(
    handle: NativeHandle,
    address: bigint,
    length: number,
    protection: number,
  ): void;
  allocateExecutableProcessMemory(handle: NativeHandle, length: number): bigint;
  createSuspendedProcess(
    executable: string,
    commandLine: string,
    cwd: string,
    environment?: NodeJS.ProcessEnv,
  ): SuspendedProcess;
  resumeThread(thread: NativeHandle): void;
  pollProcessExit(process: NativeHandle): number | null;
  terminateProcess(process: NativeHandle, exitCode: number): void;
  getForegroundWindow(): bigint | null;
  getWindowProcessId(hwnd: bigint): number;
  findTopLevelWindow(pid: number): bigint | null;
  setForegroundWindow(hwnd: bigint): boolean;
  getWindowRect(hwnd: bigint): WindowRect;
  getExtendedWindowStyle(hwnd: bigint): bigint;
  setExtendedWindowStyle(hwnd: bigint, style: bigint): void;
  clearMouseTransparentChildren(hwnd: bigint): void;
  showChildWindowsNoActivate(hwnd: bigint): void;
  installNoActivateMousePolicy(hwnd: bigint): void;
  removeNoActivateMousePolicy(hwnd: bigint): void;
  setWindowPosition(
    hwnd: bigint,
    rect: { x: number; y: number; width: number; height: number },
    noActivate: boolean,
  ): void;
  setWindowTopmost(hwnd: bigint, noActivate: boolean): void;
  setWindowBelow(hwnd: bigint, insertAfter: bigint, noActivate: boolean): void;
  isShiftPressed(): boolean;
  isLeftButtonPressed(): boolean;
  disableWindowTransitions(hwnd: bigint): void;
  startCaptionDrag(hwnd: bigint): void;
  setWindowTitle(hwnd: bigint, title: string): void;
  setWindowIconFromFile(hwnd: bigint, iconPath: string): void;
}

export const ProcessAccess = {
  terminate: 0x0001,
  createThread: 0x0002,
  virtualMemoryOperation: 0x0008,
  virtualMemoryRead: 0x0010,
  virtualMemoryWrite: 0x0020,
  queryInformation: 0x0400,
  queryLimitedInformation: 0x1000,
} as const;

export function combineAccess(...rights: number[]): number {
  return rights.reduce((combined, right) => combined | right, 0);
}

export function requirePid(pid: number): void {
  if (!Number.isInteger(pid) || pid <= 0 || pid > 0xffff_ffff)
    throw new Error(`Invalid Windows process id: ${pid}.`);
}

export function requireAddress(address: bigint): void {
  if (address <= 0n) throw new Error(`Invalid process address: ${address}.`);
}

/** DAoC 1.127 is 32-bit even when the Electron host is 64-bit. */
export function requireDaocAddress(address: bigint): void {
  requireAddress(address);
  if (address > 0xffff_ffffn)
    throw new Error(
      `DAoC address 0x${address.toString(16)} exceeds 32-bit range.`,
    );
}
