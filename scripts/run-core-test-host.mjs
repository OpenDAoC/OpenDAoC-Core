import { spawn } from "node:child_process";
import path from "node:path";
import process from "node:process";

const coreRoot = path.resolve(
  process.env.BLACKTHORN_CORE_PATH ??
    path.join(process.cwd(), "..", "blackthorn-core"),
);
const project = path.join(
  coreRoot,
  "Tests",
  "LauncherTestHost",
  "Blackthorn.Launcher.TestHost.csproj",
);
const url = process.env.BLACKTHORN_TEST_HOST_URL ?? "http://127.0.0.1:5055";

const child = spawn(
  "dotnet",
  ["run", "--project", project, "--configuration", "Release", "--", url],
  { stdio: "inherit", env: process.env, cwd: coreRoot },
);

child.on("error", (error) => {
  console.error(error);
  process.exit(1);
});
child.on("exit", (code) => process.exit(code ?? 0));

for (const signal of ["SIGINT", "SIGTERM"]) {
  process.on(signal, () => child.kill(signal));
}
