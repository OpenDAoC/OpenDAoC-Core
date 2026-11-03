import type { Win32Api, WindowRect } from "./win32-types.ts";
import { requirePid } from "./win32-types.ts";

export const WS_EX_TRANSPARENT = 0x20n;
export const WS_EX_NOACTIVATE = 0x08000000n;

export class WindowsWindowControl {
  private readonly api: Win32Api;

  public constructor(api: Win32Api) {
    this.api = api;
  }

  isProcessForeground(pid: number): boolean {
    requirePid(pid);
    const foreground = this.api.getForegroundWindow();
    return (
      foreground !== null && this.api.getWindowProcessId(foreground) === pid
    );
  }

  getForegroundWindow(): bigint | null {
    return this.api.getForegroundWindow();
  }

  focusWindow(hwnd: bigint): boolean {
    if (hwnd === 0n) return false;
    return this.api.setForegroundWindow(hwnd);
  }

  isAnyProcessForeground(pids: readonly number[]): boolean {
    const validPids = pids.filter((pid) => Number.isInteger(pid) && pid > 0);
    if (validPids.length === 0) return false;
    const foreground = this.api.getForegroundWindow();
    return (
      foreground !== null &&
      validPids.includes(this.api.getWindowProcessId(foreground))
    );
  }

  focusProcess(pid: number): boolean {
    requirePid(pid);
    const hwnd = this.api.findTopLevelWindow(pid);
    if (hwnd === null)
      throw new Error(`No visible top-level window found for PID ${pid}.`);
    return this.api.setForegroundWindow(hwnd);
  }

  getProcessWindowRect(pid: number): WindowRect {
    requirePid(pid);
    const hwnd = this.api.findTopLevelWindow(pid);
    if (hwnd === null)
      throw new Error(`No visible top-level window found for PID ${pid}.`);
    return this.api.getWindowRect(hwnd);
  }

  applyNoActivate(hwnd: bigint): void {
    this.updateStyle(hwnd, (style) => style | WS_EX_NOACTIVATE);
  }

  applyClickThrough(hwnd: bigint): void {
    this.updateStyle(
      hwnd,
      (style) => style | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT,
    );
  }

  makeInteractive(hwnd: bigint): void {
    this.updateStyle(
      hwnd,
      (style) => style & ~WS_EX_NOACTIVATE & ~WS_EX_TRANSPARENT,
    );
    this.api.clearMouseTransparentChildren(hwnd);
  }

  /**
   * Restore mouse hit-testing without changing the overlay's no-activate
   * policy. Electron's setIgnoreMouseEvents(false) normally does this, but a
   * hidden frameless window can retain WS_EX_TRANSPARENT on Windows after a
   * hide/show cycle.
   */
  makeMouseInteractive(hwnd: bigint): void {
    this.updateStyle(hwnd, (style) => style & ~WS_EX_TRANSPARENT);
    this.api.clearMouseTransparentChildren(hwnd);
  }

  showChildWindowsNoActivate(hwnd: bigint): void {
    if (hwnd === 0n) throw new Error("A non-zero HWND is required.");
    this.api.showChildWindowsNoActivate(hwnd);
  }

  installNoActivateMousePolicy(hwnd: bigint): void {
    if (hwnd === 0n) throw new Error("A non-zero HWND is required.");
    this.api.installNoActivateMousePolicy(hwnd);
  }

  removeNoActivateMousePolicy(hwnd: bigint): void {
    if (hwnd === 0n) throw new Error("A non-zero HWND is required.");
    this.api.removeNoActivateMousePolicy(hwnd);
  }

  enableInput(hwnd: bigint): void {
    this.updateStyle(hwnd, (style) => style & ~WS_EX_NOACTIVATE);
    if (!this.api.setForegroundWindow(hwnd))
      throw new Error(
        `Windows rejected the foreground request for HWND 0x${hwnd.toString(16)}.`,
      );
  }

  resize(
    hwnd: bigint,
    x: number,
    y: number,
    width: number,
    height: number,
  ): void {
    for (const value of [x, y, width, height])
      if (!Number.isInteger(value))
        throw new Error("Window bounds must be integers.");
    if (width <= 0 || height <= 0)
      throw new Error("Window size must be positive.");
    this.api.setWindowPosition(hwnd, { x, y, width, height }, true);
  }

  startShiftDrag(hwnd: bigint): boolean {
    if (hwnd === 0n) throw new Error("A non-zero HWND is required.");
    if (!this.isShiftPressed()) return false;
    this.startDrag(hwnd);
    return true;
  }

  isShiftPressed(): boolean {
    return this.api.isShiftPressed();
  }

  isLeftButtonPressed(): boolean {
    return this.api.isLeftButtonPressed();
  }

  disableTransitions(hwnd: bigint): void {
    if (hwnd === 0n) throw new Error("A non-zero HWND is required.");
    this.api.disableWindowTransitions(hwnd);
  }

  placeBelowNoActivate(hwnd: bigint, aboveHwnd: bigint): void {
    if (hwnd === 0n || aboveHwnd === 0n)
      throw new Error("A non-zero HWND is required.");
    this.api.setWindowBelow(hwnd, aboveHwnd, true);
  }

  makeTopmostNoActivate(hwnd: bigint): void {
    if (hwnd === 0n) throw new Error("A non-zero HWND is required.");
    this.api.setWindowTopmost(hwnd, true);
  }

  startDrag(hwnd: bigint): void {
    if (hwnd === 0n) throw new Error("A non-zero HWND is required.");
    this.api.startCaptionDrag(hwnd);
  }

  private updateStyle(
    hwnd: bigint,
    transform: (style: bigint) => bigint,
  ): void {
    if (hwnd === 0n) throw new Error("A non-zero HWND is required.");
    const before = this.api.getExtendedWindowStyle(hwnd);
    this.api.setExtendedWindowStyle(hwnd, transform(before));
  }
}
