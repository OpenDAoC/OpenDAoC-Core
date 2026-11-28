import assert from "node:assert/strict";
import test from "node:test";
import { invokeCommand, registerCommand } from "./command-registry.ts";

test("native command errors expose filesystem details and CEF guidance", async () => {
  const unregister = registerCommand("prepare_cef_runtime", async () => {
    const error = Object.assign(
      new Error(
        "Failed to extract ZIP archive entry 'bin/btui_cef_host.exe' to 'C:\\Users\\player\\AppData\\Local\\Blackthorn\\btui-cef\\installing\\bin\\btui_cef_host.exe'",
      ),
      {
        code: "EPERM",
        path: "C:\\Users\\player\\AppData\\Local\\Blackthorn\\btui-cef\\installing\\bin\\btui_cef_host.exe",
      },
    );
    throw new Error("Preparing the in-game UI runtime failed", {
      cause: error,
    });
  });

  try {
    await assert.rejects(
      invokeCommand("prepare_cef_runtime", {}, 1),
      (error: unknown) => {
        assert(error instanceof Error);
        assert.match(error.message, /EPERM/);
        assert.match(error.message, /btui_cef_host\.exe/);
        assert.match(error.message, /Windows blocked a runtime file/);
        return true;
      },
    );
  } finally {
    unregister();
  }
});

test("run_command gives CEF recovery guidance for spawn UNKNOWN", async () => {
  const unregister = registerCommand("run_command", async () => {
    throw new Error("Starting the in-game UI runtime failed", {
      cause: Object.assign(new Error("spawn UNKNOWN"), {
        code: "UNKNOWN",
        syscall: "spawn",
      }),
    });
  });

  try {
    await assert.rejects(
      invokeCommand("run_command", {}, 1),
      (error: unknown) => {
        assert(error instanceof Error);
        assert.match(error.message, /spawn UNKNOWN/);
        assert.match(error.message, /Protection history/);
        assert.match(error.message, /Companion/);
        assert.doesNotMatch(error.message, /Visual C\+\+/);
        assert.doesNotMatch(error.message, /configured game folder/);
        return true;
      },
    );
  } finally {
    unregister();
  }
});

for (const [cause, expected] of [
  ["defender", /allow or restore btui_cef_host\.exe/],
  ["smart-app-control", /Turn it off in Windows Security/],
  ["missing", /removed or damaged.*downloaded fresh/],
] as const) {
  test(`run_command spawn UNKNOWN guidance for ${cause}`, async () => {
    const unregister = registerCommand("run_command", async () => {
      const spawnFailure = Object.assign(
        new Error("CEF host spawn failed: spawn UNKNOWN", {
          cause: Object.assign(new Error("spawn UNKNOWN"), {
            code: "UNKNOWN",
            syscall: "spawn",
          }),
        }),
        { cefSpawnBlock: { cause, detail: "test" } },
      );
      throw new Error("Starting the in-game UI runtime failed", {
        cause: spawnFailure,
      });
    });
    try {
      await assert.rejects(
        invokeCommand("run_command", {}, 1),
        (error: unknown) => {
          assert(error instanceof Error);
          assert.match(error.message, expected);
          return true;
        },
      );
    } finally {
      unregister();
    }
  });
}
