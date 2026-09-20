import { readdir, stat, writeFile } from "node:fs/promises";
import path from "node:path";

export const LAUNCHER_OWNERSHIP_MANIFEST = "blackthorn-launcher-files.txt";

async function collectFiles(root, current = root, files = []) {
  const entries = await readdir(current, { withFileTypes: true });

  for (const entry of entries) {
    const absolutePath = path.join(current, entry.name);
    const relativePath = path.relative(root, absolutePath);

    if (relativePath === LAUNCHER_OWNERSHIP_MANIFEST) continue;

    if (entry.isDirectory()) {
      await collectFiles(root, absolutePath, files);
    } else if (entry.isFile()) {
      files.push(relativePath.split(path.sep).join("/"));
    }
  }

  return files;
}

export async function listLauncherFiles(appOutDir) {
  const files = await collectFiles(appOutDir);
  return files.sort((left, right) => left.localeCompare(right));
}

export async function writeLauncherOwnershipManifest(appOutDir) {
  const files = await listLauncherFiles(appOutDir);
  const manifestPath = path.join(appOutDir, LAUNCHER_OWNERSHIP_MANIFEST);

  await writeFile(manifestPath, `${files.join("\r\n")}\r\n`, "utf8");
  return { manifestPath, files };
}

export default async function afterPack(context) {
  // The custom ownership-aware removal is currently used by the Windows NSIS
  // target. Do not add an implementation detail to other platform packages.
  if (context.electronPlatformName !== "win32") return;

  const koffiNative = path.join(
    context.appOutDir,
    "resources",
    "app.asar.unpacked",
    "node_modules",
    "@koromix",
    "koffi-win32-x64",
    "win32_x64",
    "koffi.node",
  );
  if (
    !(await stat(koffiNative).then(
      (value) => value.isFile(),
      () => false,
    ))
  )
    throw new Error(
      `Windows Koffi native module is missing from the package: ${koffiNative}`,
    );

  await writeLauncherOwnershipManifest(context.appOutDir);
}
