import assert from "node:assert/strict";
import { mkdir, mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import test from "node:test";
import {
  describeBtuiProcess,
  getWindowsBtuiProcessDiagnostics,
} from "./btui-process-diagnostics.ts";

test("CEF process roles are described without returning sensitive command lines", async () => {
  const diagnostics = await getWindowsBtuiProcessDiagnostics({
    async query() {
      return [
        {
          ProcessId: 41,
          ParentProcessId: 10,
          WorkingSetSize: "1048576",
          CommandLine:
            "btui_cef_host.exe --window=map|http://localhost/?btuiRelayToken=secret|1|1|0|0 --window=chat|http://localhost/|1|1|0|0",
        },
        {
          ProcessId: 42,
          ParentProcessId: 41,
          WorkingSetSize: 2048,
          CommandLine:
            'btui_cef_host.exe --type=utility --utility-sub-type="network.mojom.NetworkService" --token=secret',
        },
      ];
    },
  });

  assert.deepEqual(diagnostics, [
    {
      pid: 41,
      parentPid: 10,
      memoryBytes: 1048576,
      pages: [],
      role: "BTUI host",
      detail: "Coordinates 2 in-game UI windows.",
    },
    {
      pid: 42,
      parentPid: 41,
      memoryBytes: 2048,
      pages: [],
      role: "Network service",
      detail: "Handles HTTP and WebSocket traffic for BTUI pages.",
    },
  ]);
});

test("common Chromium subprocesses have player-readable roles", () => {
  assert.equal(
    describeBtuiProcess("btui_cef_host.exe --type=renderer").role,
    "UI renderer",
  );
  assert.equal(
    describeBtuiProcess("btui_cef_host.exe --type=gpu-process").role,
    "Graphics process",
  );
  assert.equal(
    describeBtuiProcess("btui_cef_host.exe --type=crashpad-handler").role,
    "Crash reporter",
  );
});

test("renderer diagnostics include pages published by the native CEF host", async () => {
  const temporary = await mkdtemp(path.join(tmpdir(), "btui-renderers-"));
  try {
    const registry = path.join(temporary, "btui-mvp.registry");
    const rendererDirectory = `${registry}.renderers`;
    await mkdir(rendererDirectory);
    await writeFile(
      path.join(rendererDirectory, "7.txt"),
      "314\nmap\n/btui/map\n",
    );

    const diagnostics = await getWindowsBtuiProcessDiagnostics({
      async query() {
        return [
          {
            ProcessId: 200,
            ParentProcessId: 100,
            CommandLine: `btui_cef_host.exe --registry=\"${registry}\"`,
          },
          {
            ProcessId: 314,
            ParentProcessId: 200,
            CommandLine: "btui_cef_host.exe --type=renderer",
          },
        ];
      },
    });

    assert.deepEqual(diagnostics[1].pages, [
      { key: "map", route: "/btui/map" },
    ]);
    assert.equal("commandLine" in diagnostics[1], false);
  } finally {
    await rm(temporary, { recursive: true, force: true });
  }
});
