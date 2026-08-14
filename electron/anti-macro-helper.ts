import koffi from "koffi";
import { writeSync } from "node:fs";
import { LAUNCHER_CLIPBOARD_PASTE_INPUT_TAG } from "./injected-input-contract.js";

const pid = Number(process.argv[2]);
if (process.platform !== "win32" || !Number.isInteger(pid) || pid <= 0)
  process.exit(2);
const user32 = koffi.load("user32.dll");
const POINT = koffi.struct("BT_AM_POINT", { x: "int32_t", y: "int32_t" });
const KEY = koffi.struct("BT_AM_KEY", {
  vkCode: "uint32_t",
  scanCode: "uint32_t",
  flags: "uint32_t",
  time: "uint32_t",
  dwExtraInfo: "uintptr_t",
});
const MOUSE = koffi.struct("BT_AM_MOUSE", {
  pt: POINT,
  mouseData: "uint32_t",
  flags: "uint32_t",
  time: "uint32_t",
  dwExtraInfo: "uintptr_t",
});
const MSG = koffi.struct("BT_AM_MSG", {
  hwnd: "uintptr_t",
  message: "uint32_t",
  wParam: "uintptr_t",
  lParam: "intptr_t",
  time: "uint32_t",
  pt: POINT,
});
const HookProc = koffi.proto("__stdcall", "BT_AM_HOOK_PROC", "intptr_t", [
  "int32_t",
  "uintptr_t",
  "intptr_t",
]);
const EventProc = koffi.proto("__stdcall", "BT_AM_EVENT_PROC", "void", [
  "uintptr_t",
  "uint32_t",
  "uintptr_t",
  "int32_t",
  "int32_t",
  "uint32_t",
  "uint32_t",
]);
const SetWindowsHookExW = user32.func(
  "__stdcall",
  "SetWindowsHookExW",
  "uintptr_t",
  ["int32_t", koffi.pointer(HookProc), "uintptr_t", "uint32_t"],
);
const CallNextHookEx = user32.func("__stdcall", "CallNextHookEx", "intptr_t", [
  "uintptr_t",
  "int32_t",
  "uintptr_t",
  "intptr_t",
]);
const SetWinEventHook = user32.func(
  "__stdcall",
  "SetWinEventHook",
  "uintptr_t",
  [
    "uint32_t",
    "uint32_t",
    "uintptr_t",
    koffi.pointer(EventProc),
    "uint32_t",
    "uint32_t",
    "uint32_t",
  ],
);
const GetForegroundWindow = user32.func(
  "__stdcall",
  "GetForegroundWindow",
  "uintptr_t",
  [],
);
const GetWindowThreadProcessId = user32.func(
  "__stdcall",
  "GetWindowThreadProcessId",
  "uint32_t",
  ["uintptr_t", koffi.out(koffi.pointer("uint32_t"))],
);
const GetMessageW = user32.func("__stdcall", "GetMessageW", "int32_t", [
  koffi.out(koffi.pointer(MSG)),
  "uintptr_t",
  "uint32_t",
  "uint32_t",
]);
const TranslateMessage = user32.func(
  "__stdcall",
  "TranslateMessage",
  "int32_t",
  [koffi.pointer(MSG)],
);
const DispatchMessageW = user32.func(
  "__stdcall",
  "DispatchMessageW",
  "intptr_t",
  [koffi.pointer(MSG)],
);

let foreground = false;
const emit = (value: object) => writeSync(1, `${JSON.stringify(value)}\n`);
const pendingEvents: object[] = [];
let eventFlushScheduled = false;
const emitOutsideHook = (value: object) => {
  pendingEvents.push(value);
  if (eventFlushScheduled) return;
  eventFlushScheduled = true;
  setImmediate(() => {
    eventFlushScheduled = false;
    const batch = pendingEvents
      .splice(0)
      .map((event) => `${JSON.stringify(event)}\n`)
      .join("");
    process.stdout.write(batch);
  });
};
const direction = (message: number) =>
  message === 0x100 || message === 0x104
    ? "down"
    : message === 0x101 || message === 0x105
      ? "up"
      : null;
const keyName = (vk: number) =>
  vk >= 0x30 && vk <= 0x5a
    ? String.fromCharCode(vk)
    : ((
        {
          8: "Backspace",
          9: "Tab",
          13: "Enter",
          16: "Shift",
          17: "Ctrl",
          18: "Alt",
          27: "Escape",
          32: "Space",
        } as Record<number, string>
      )[vk] ?? `VK_0x${vk.toString(16).toUpperCase()}`);
const mouseLabel = (message: number) =>
  (
    ({
      0x200: "Moved the mouse",
      0x201: "Pressed the left mouse button",
      0x202: "Released the left mouse button",
      0x204: "Pressed the right mouse button",
      0x205: "Released the right mouse button",
      0x207: "Pressed the middle mouse button",
      0x208: "Released the middle mouse button",
      0x20a: "Scrolled the mouse wheel",
    }) as Record<number, string>
  )[message] ?? "Used the mouse";
const keyboard = koffi.register(
  (code: number, message: number | bigint, lparam: number | bigint) => {
    if (code >= 0 && foreground) {
      const info = koffi.decode(lparam, KEY) as {
        vkCode: number;
        flags: number;
        dwExtraInfo: number | bigint;
      };
      // Low-level hook callbacks must return promptly. In particular, many
      // laptop and OEM keyboard drivers synthesize Print Screen, setting the
      // injected flag even though it is a legitimate system action. Never
      // report that key as macro evidence, and defer all pipe I/O until after
      // Windows has finished dispatching the hook callback.
      const launcherClipboardPaste =
        BigInt(info.dwExtraInfo) === LAUNCHER_CLIPBOARD_PASTE_INPUT_TAG;
      if (
        (info.flags & 0x10) !== 0 &&
        info.vkCode !== 0x2c &&
        !launcherClipboardPaste
      ) {
        const name = keyName(info.vkCode);
        const keyDirection = direction(Number(message));
        emitOutsideHook({
          type: "injected-input",
          eventKind: "keyboard",
          detectedAtMs: Date.now(),
          summaryLine: `${keyDirection === "down" ? "Pressed" : keyDirection === "up" ? "Released" : "Used key"} ${name}`,
          keyName: name,
          keyDirection,
        });
      }
    }
    return CallNextHookEx(0, code, message, lparam);
  },
  koffi.pointer(HookProc),
);
const mouse = koffi.register(
  (code: number, message: number | bigint, lparam: number | bigint) => {
    if (code >= 0 && foreground) {
      const info = koffi.decode(lparam, MOUSE) as {
        pt: { x: number; y: number };
        flags: number;
      };
      if ((info.flags & 0x01) !== 0)
        emitOutsideHook({
          type: "injected-input",
          eventKind: "mouse",
          detectedAtMs: Date.now(),
          summaryLine: `${mouseLabel(Number(message))} at screen position (${info.pt.x}, ${info.pt.y})`,
          keyName: null,
          keyDirection: null,
        });
    }
    return CallNextHookEx(0, code, message, lparam);
  },
  koffi.pointer(HookProc),
);
const event = koffi.register(
  (_hook: unknown, _event: number, hwnd: number | bigint) => {
    const target: number[] = [0];
    GetWindowThreadProcessId(hwnd, target);
    foreground = target[0] === pid;
  },
  koffi.pointer(EventProc),
);
const initialPid: number[] = [0];
GetWindowThreadProcessId(GetForegroundWindow(), initialPid);
foreground = initialPid[0] === pid;
const keyboardHook = SetWindowsHookExW(13, keyboard, 0, 0);
const mouseHook = SetWindowsHookExW(14, mouse, 0, 0);
const eventHook = SetWinEventHook(3, 3, 0, event, 0, 0, 0);
if (!keyboardHook || !mouseHook || !eventHook) {
  emit({
    type: "error",
    message: "Failed to install one or more anti-macro Windows hooks.",
  });
  process.exit(3);
}
emit({ type: "ready", pid });
const message = {
  hwnd: 0,
  message: 0,
  wParam: 0,
  lParam: 0,
  time: 0,
  pt: { x: 0, y: 0 },
};
while (GetMessageW(message, 0, 0, 0) > 0) {
  TranslateMessage(message);
  DispatchMessageW(message);
}
