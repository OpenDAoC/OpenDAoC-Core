import fs from "node:fs";

const packageFile = new URL("./package.json", import.meta.url);
const lockFile = new URL("./package-lock.json", import.meta.url);
const manifest = JSON.parse(fs.readFileSync(packageFile, "utf8"));
const match = /^(\d+)\.(\d+)\.(\d+)(?:-(\d+))?$/.exec(manifest.version);
if (!match) throw new Error(`Unsupported version '${manifest.version}'`);

const patch = Number(match[3]) + (match[4] === undefined ? 1 : 0);
const next = `${match[1]}.${match[2]}.${patch}`;
manifest.version = next;
fs.writeFileSync(packageFile, `${JSON.stringify(manifest, null, 2)}\n`);

const lock = JSON.parse(fs.readFileSync(lockFile, "utf8"));
lock.version = next;
lock.packages[""].version = next;
fs.writeFileSync(lockFile, `${JSON.stringify(lock, null, 2)}\n`);
console.log(next);
