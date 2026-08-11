import assert from "node:assert/strict";
import { mkdtemp, mkdir, readFile, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { ClientBootstrapInstaller } from "./client-bootstrap.ts";

test("client bootstrap copies new resources/client-installer once and constructs commands", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-bootstrap-"));
  const resources = path.join(root, "resources");
  const source = path.join(resources, "client-installer");
  const target = path.join(root, "game");
  await mkdir(source, { recursive: true });
  await writeFile(path.join(source, "camelot.exe"), "bootstrap");
  await writeFile(path.join(source, "patch.cfg"), "patch");
  const installer = new ClientBootstrapInstaller(resources);
  assert.equal((await installer.ensure(target)).installed, true);
  assert.equal(await readFile(path.join(target, "patch.cfg"), "utf8"), "patch");
  assert.equal((await installer.ensure(target)).installed, false);
  assert.equal(
    installer.camelotLaunchCommand(target).command,
    path.join(target, "camelot.exe"),
  );
});

test("client bootstrap normalizes an existing Electronic Arts nested install", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-bootstrap-nested-"));
  const nested = path.join(
    root,
    "game",
    "Electronic Arts",
    "Dark Age of Camelot",
  );
  await mkdir(nested, { recursive: true });
  await writeFile(path.join(nested, "camelot.exe"), "existing");
  const result = await new ClientBootstrapInstaller(
    path.join(root, "resources"),
  ).ensure(path.join(root, "game"));
  assert.equal(result.installed, false);
  assert.equal(
    await readFile(path.join(root, "game", "camelot.exe"), "utf8"),
    "existing",
  );
});

test("client bootstrap preserves ui/maps when map patching is disabled", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-bootstrap-maps-"));
  const resources = path.join(root, "resources", "client-installer");
  const target = path.join(root, "game");
  await mkdir(path.join(resources, "ui", "maps"), { recursive: true });
  await mkdir(path.join(target, "ui", "maps"), { recursive: true });
  await writeFile(path.join(resources, "camelot.exe"), "bootstrap");
  await writeFile(path.join(resources, "ui", "maps", "remote.map"), "new");
  await writeFile(path.join(target, "ui", "maps", "local.map"), "keep");

  await new ClientBootstrapInstaller(path.join(root, "resources")).ensure(
    target,
    undefined,
    { disableMapPatching: true },
  );

  assert.equal(
    await readFile(path.join(target, "camelot.exe"), "utf8"),
    "bootstrap",
  );
  assert.equal(
    await readFile(path.join(target, "ui", "maps", "local.map"), "utf8"),
    "keep",
  );
  await assert.rejects(() =>
    readFile(path.join(target, "ui", "maps", "remote.map")),
  );
});
