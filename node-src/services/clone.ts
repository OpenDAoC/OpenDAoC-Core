/**
 * Electron 22 runs on Node 16, where structuredClone is not available.
 * Launcher state and patches are JSON-compatible, so a JSON fallback is
 * sufficient for the legacy runtime while newer runtimes keep native cloning.
 */
export function cloneSerializable<Value>(value: Value): Value {
  const nativeClone = (
    globalThis as typeof globalThis & {
      structuredClone?: <T>(value: T) => T;
    }
  ).structuredClone;

  if (typeof nativeClone === "function") return nativeClone(value);
  return JSON.parse(JSON.stringify(value)) as Value;
}
