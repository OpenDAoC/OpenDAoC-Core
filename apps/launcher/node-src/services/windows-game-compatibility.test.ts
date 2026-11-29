import assert from "node:assert/strict";
import test from "node:test";
import {
  applyWindowsGameCompatibility,
  mergeAppCompatLayers,
  mergeUserGpuPreferences,
} from "./windows-game-compatibility.ts";

const APP_COMPAT_LAYERS_KEY =
  "HKCU\\Software\\Microsoft\\Windows NT\\CurrentVersion\\AppCompatFlags\\Layers";
const USER_GPU_PREFERENCES_KEY =
  "HKCU\\Software\\Microsoft\\DirectX\\UserGpuPreferences";

function fakeRegistry(initial: Map<string, string>) {
  const values = new Map(initial);
  const calls: Array<{ command: string; args: readonly string[] }> = [];
  const processes = {
    async run(command: string, args: readonly string[]) {
      calls.push({ command, args });
      const key = `${args[1]}\0${args[3]}`;
      if (args[0] === "query") {
        const value = values.get(key);
        return value === undefined
          ? { stdout: "", stderr: "", exitCode: 1 }
          : {
              stdout: `HKEY_CURRENT_USER\\...\n    ${args[3]}    REG_SZ    ${value}\n`,
              stderr: "",
              exitCode: 0,
            };
      }
      if (args[0] === "add") values.set(key, args[7]);
      return { stdout: "", stderr: "", exitCode: 0 };
    },
  };
  return { calls, values, processes };
}

test("Windows compatibility preferences merge without replacing user settings", async () => {
  assert.equal(
    mergeAppCompatLayers("~ DISABLEDXMAXIMIZEDWINDOWEDMODE"),
    "~ DISABLEDXMAXIMIZEDWINDOWEDMODE ARM64CHPEDISABLED",
  );
  assert.equal(
    mergeAppCompatLayers("~ ARM64CHPEDISABLED"),
    "~ ARM64CHPEDISABLED",
  );
  assert.equal(
    mergeUserGpuPreferences("SomeSetting=1;GpuPreference=1;"),
    "SomeSetting=1;GpuPreference=2;",
  );

  const gamePath = String.raw`C:\Blackthorn\Blackthorn Client\game1127.dll`;
  const registry = fakeRegistry(
    new Map([
      [
        `${APP_COMPAT_LAYERS_KEY}\0${gamePath}`,
        "~ DISABLEDXMAXIMIZEDWINDOWEDMODE",
      ],
      [
        `${USER_GPU_PREFERENCES_KEY}\0${gamePath}`,
        "SomeSetting=1;GpuPreference=1;",
      ],
    ]),
  );
  const first = await applyWindowsGameCompatibility(gamePath, {
    processes: registry.processes,
    environment: { SystemRoot: String.raw`C:\Windows` },
  });

  assert.equal(first.arm64ChpeDisabled, true);
  assert.equal(first.highPerformanceGpu, true);
  assert.deepEqual(first.errors, []);
  assert.equal(
    registry.values.get(`${APP_COMPAT_LAYERS_KEY}\0${gamePath}`),
    "~ DISABLEDXMAXIMIZEDWINDOWEDMODE ARM64CHPEDISABLED",
  );
  assert.equal(
    registry.values.get(`${USER_GPU_PREFERENCES_KEY}\0${gamePath}`),
    "SomeSetting=1;GpuPreference=2;",
  );

  const addCount = registry.calls.filter(
    ({ args }) => args[0] === "add",
  ).length;
  assert.equal(addCount, 2);

  await applyWindowsGameCompatibility(gamePath, {
    processes: registry.processes,
    environment: { SystemRoot: String.raw`C:\Windows` },
  });
  assert.equal(
    registry.calls.filter(({ args }) => args[0] === "add").length,
    addCount,
  );
});
