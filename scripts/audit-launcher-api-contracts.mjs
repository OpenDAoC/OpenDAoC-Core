import { readFile, readdir } from "node:fs/promises";
import path from "node:path";
import process from "node:process";

const launcherRoot = process.cwd();
const coreRoot = path.resolve(
  process.env.BLACKTHORN_CORE_PATH ??
    path.join(launcherRoot, "..", "blackthorn-core"),
);

async function filesUnder(root, extensions) {
  const found = [];
  for (const entry of await readdir(root, { withFileTypes: true })) {
    const fullPath = path.join(root, entry.name);
    if (entry.isDirectory())
      found.push(...(await filesUnder(fullPath, extensions)));
    else if (extensions.some((extension) => entry.name.endsWith(extension)))
      found.push(fullPath);
  }
  return found;
}

const normalize = (value) => {
  const withoutQuery = value
    .replace(/\$\{[^}]*query[^}]*\}$/i, "")
    .split("?")[0];
  const withoutOrigin = withoutQuery.replace(/^https?:\/\/[^/]+\/?/i, "");
  return `/${withoutOrigin.replace(/^\/+|\/+$/g, "")}`
    .replace(/\$\{[^}]+\}/g, "{}")
    .replace(/\{[^}]+\}/g, "{}");
};

const launcherCalls = [];
for (const file of await filesUnder(path.join(launcherRoot, "src"), [
  ".ts",
  ".tsx",
])) {
  if (/\.(?:test|spec)\.[^.]+$/.test(file)) continue;
  const source = await readFile(file, "utf8");
  const regex = /http(Get|Post|Put|Delete)\s*\(\s*([`'"])(.*?)\2/gs;
  for (const match of source.matchAll(regex)) {
    const rawPath = match[3];
    if (
      !rawPath ||
      rawPath.includes("config?.devMode") ||
      (rawPath.includes("${") && rawPath.includes(" ? ")) ||
      (rawPath.includes("${") && !rawPath.includes("}"))
    )
      continue;
    launcherCalls.push({
      method: match[1].toUpperCase(),
      path: normalize(rawPath),
      file,
    });
  }
}

const coreRoutes = [];
for (const file of await filesUnder(path.join(coreRoot, "GameServer"), [
  ".cs",
])) {
  const source = await readFile(file, "utf8");
  for (const match of source.matchAll(
    /\[APIRoute\(APIMethod\.(GET|POST|PUT|DELETE),\s*"([^"]+)"/g,
  )) {
    coreRoutes.push({ method: match[1], path: normalize(match[2]) });
  }
  for (const match of source.matchAll(
    /\.Map(Get|Post|Put|Delete)\(\s*"([^"]+)"/g,
  )) {
    coreRoutes.push({
      method: match[1].toUpperCase(),
      path: normalize(match[2]),
    });
  }
}

const routePattern = (route) =>
  new RegExp(
    `^${route.replace(/[.*+?^${}()|[\]\\]/g, "\\$&").replaceAll("\\{\\}", "[^/]+")}$`,
  );
const missing = launcherCalls.filter(
  (call) =>
    !coreRoutes.some(
      (route) =>
        route.method === call.method &&
        (routePattern(route.path).test(call.path) ||
          routePattern(call.path).test(route.path)),
    ),
);

const uniqueMissing = [
  ...new Map(
    missing.map((item) => [`${item.method} ${item.path}`, item]),
  ).values(),
];
const knownMissing = new Set([
  "GET /merchant/current",
  "GET /merchant/buyback-items",
  "GET /spellcraftable-armor",
  "POST /player-info/lookup",
  "GET /realmhonor/all-skills",
  "GET /realmhonor/player-skills",
  "POST /realmhonor/purchase-skill",
]);
const unexpectedMissing = uniqueMissing.filter(
  (call) => !knownMissing.has(`${call.method} ${call.path}`),
);
const observedKnownMissing = uniqueMissing.filter((call) =>
  knownMissing.has(`${call.method} ${call.path}`),
);

if (observedKnownMissing.length) {
  console.warn("Known launcher/core contract gaps (tracked by the harness):");
  for (const call of observedKnownMissing)
    console.warn(`  ${call.method} ${call.path}`);
}

if (unexpectedMissing.length) {
  console.error("Launcher API calls without a matching blackthorn-core route:");
  for (const call of unexpectedMissing) {
    console.error(
      `  ${call.method} ${call.path} (${path.relative(launcherRoot, call.file)})`,
    );
  }
  process.exit(1);
}

console.log(
  `Validated ${launcherCalls.length} launcher calls against ${coreRoutes.length} core routes.`,
);
