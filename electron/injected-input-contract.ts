// Keep this value within the 32-bit range: the native bridge is a 32-bit DLL,
// while the Electron anti-macro helper may run as a 64-bit process.
export const LAUNCHER_CLIPBOARD_PASTE_INPUT_TAG = 0x42545045n;
