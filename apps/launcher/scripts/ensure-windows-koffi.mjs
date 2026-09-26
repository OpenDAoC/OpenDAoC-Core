import { cp, mkdtemp, readdir, readFile, rm, stat } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { execFile } from "node:child_process";
import { promisify } from "node:util";

const execFileAsync = promisify(execFile);
const launcherRoot = path.resolve(
  fileURLToPath(new URL("..", import.meta.url)),
);
const packageName = "@koromix/koffi-win32-x64";
const packageDirectory = path.join(
  launcherRoot,
  "node_modules",
  "@koromix",
  "koffi-win32-x64",
);
const nativeBinary = path.join(packageDirectory, "win32_x64", "koffi.node");

async function isFile(file) {
  return stat(file).then(
    (value) => value.isFile(),
    () => false,
  );
}

if (!(await isFile(nativeBinary))) {
  const koffi = JSON.parse(
    await readFile(
      path.join(launcherRoot, "node_modules", "koffi", "package.json"),
      "utf8",
    ),
  );
  if (typeof koffi.version !== "string")
    throw new Error("Could not determine the installed Koffi version.");

  const temporary = await mkdtemp(path.join(os.tmpdir(), "blackthorn-koffi-"));
  try {
    const npm = process.platform === "win32" ? "npm.cmd" : "npm";
    await execFileAsync(
      npm,
      [
        "pack",
        `${packageName}@${koffi.version}`,
        "--ignore-scripts",
        "--pack-destination",
        temporary,
      ],
      { cwd: launcherRoot, maxBuffer: 1024 * 1024 },
    );
    const archive = (await readdir(temporary)).find((name) =>
      name.endsWith(".tgz"),
    );
    if (!archive) throw new Error(`npm pack did not create ${packageName}.`);
    await execFileAsync(
      "tar",
      ["-xzf", path.join(temporary, archive), "-C", temporary],
      { maxBuffer: 1024 * 1024 },
    );
    await rm(packageDirectory, { recursive: true, force: true });
    await cp(path.join(temporary, "package"), packageDirectory, {
      recursive: true,
    });
  } finally {
    await rm(temporary, { recursive: true, force: true });
  }
}

if (!(await isFile(nativeBinary)))
  throw new Error(`Windows Koffi native module is missing: ${nativeBinary}`);

console.info(`Windows Koffi native module ready: ${nativeBinary}`);
