import assert from "node:assert/strict";
import { mkdtemp, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { diagnoseCefHostSpawnBlock } from "./cef-spawn-diagnosis.ts";
import type { CommandResult } from "./types.ts";

const environment = { SystemRoot: "C:\\Windows" };

function fakeRun(replies: { defender?: string; reg?: string; fail?: boolean }) {
  const calls: string[] = [];
  return {
    calls,
    processes: {
      async run(command: string): Promise<CommandResult> {
        calls.push(command);
        if (replies.fail) throw new Error("query failed");
        if (/powershell/i.test(command))
          return { stdout: replies.defender ?? "", stderr: "", exitCode: 0 };
        return { stdout: replies.reg ?? "", stderr: "", exitCode: 0 };
      },
    },
  };
}

async function hostExe(contents: string | Buffer): Promise<string> {
  const folder = await mkdtemp(path.join(os.tmpdir(), "bt-cef-spawn-"));
  const file = path.join(folder, "btui_cef_host.exe");
  await writeFile(file, contents);
  return file;
}

const sacOn =
  "\r\nHKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Control\\CI\\Policy\r\n    VerifiedAndReputablePolicyState    REG_DWORD    0x1\r\n";

test("a missing host exe is reported without querying Windows", async () => {
  const run = fakeRun({ reg: sacOn });
  const folder = await mkdtemp(path.join(os.tmpdir(), "bt-cef-spawn-"));
  const block = await diagnoseCefHostSpawnBlock(
    path.join(folder, "btui_cef_host.exe"),
    { processes: run.processes, environment },
  );
  assert.equal(block?.cause, "missing");
  assert.deepEqual(run.calls, []);
});

test("an emptied host exe is reported as damaged", async () => {
  const block = await diagnoseCefHostSpawnBlock(await hostExe(""), {
    processes: fakeRun({}).processes,
    environment,
  });
  assert.equal(block?.cause, "damaged");
});

test("a Defender detection wins over Smart App Control", async () => {
  const block = await diagnoseCefHostSpawnBlock(await hostExe("MZ..."), {
    processes: fakeRun({
      defender:
        "Trojan:Win32/Wacatac.B!ml|file:_C:\\Users\\p\\AppData\\Local\\Blackthorn\\btui-cef\\x\\btui_cef_host.exe\r\n",
      reg: sacOn,
    }).processes,
    environment,
  });
  assert.equal(block?.cause, "defender");
  assert.match(block!.detail, /Wacatac/);
});

test("Smart App Control on is reported", async () => {
  const run = fakeRun({ reg: sacOn });
  const block = await diagnoseCefHostSpawnBlock(await hostExe("MZ..."), {
    processes: run.processes,
    environment,
  });
  assert.equal(block?.cause, "smart-app-control");
  assert.ok(run.calls.includes("C:\\Windows\\System32\\reg.exe"));
});

test("Smart App Control in evaluation mode does not count", async () => {
  const block = await diagnoseCefHostSpawnBlock(await hostExe("MZ..."), {
    processes: fakeRun({ reg: sacOn.replace("0x1", "0x2") }).processes,
    environment,
  });
  assert.equal(block, undefined);
});

test("failing queries give no diagnosis instead of throwing", async () => {
  const block = await diagnoseCefHostSpawnBlock(await hostExe("MZ..."), {
    processes: fakeRun({ fail: true }).processes,
    environment,
  });
  assert.equal(block, undefined);
});
