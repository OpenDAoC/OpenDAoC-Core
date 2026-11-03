import fs from "node:fs";
import path from "node:path";
import zlib from "node:zlib";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const launcherRoot = path.resolve(__dirname, "..");

const DEFAULT_ZONES_DIR = String.raw`C:\Users\joshg\Downloads\daocblackthorn (1)\zones`;
const CANVAS_SIZE = 2048;
const MAP_PAD = 220;
const TITLE_H = 0;
const FLOOR_COLORS = [
  "#5f6868",
  "#667070",
  "#6b7474",
  "#707879",
  "#5a6263",
  "#636c6c",
];

function parseArgs(argv) {
  const args = {
    zone: 129,
    zonesDir: DEFAULT_ZONES_DIR,
    out: path.join(
      launcherRoot,
      "public",
      "client",
      "maps",
      "zone129_2048.jpg",
    ),
    svgOut: path.join(
      launcherRoot,
      "public",
      "client",
      "maps",
      "zone129_2048.svg",
    ),
    zMin: null,
    zMax: null,
  };

  for (let i = 2; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--zone") args.zone = Number(argv[++i]);
    else if (arg === "--zones-dir") args.zonesDir = argv[++i];
    else if (arg === "--out") args.out = argv[++i];
    else if (arg === "--svg-out") args.svgOut = argv[++i];
    else if (arg === "--z-min") args.zMin = Number(argv[++i]);
    else if (arg === "--z-max") args.zMax = Number(argv[++i]);
    else if (arg === "--help") {
      console.log(
        "Usage: node scripts/create-dungeon-map.mjs --zone 129 --zones-dir <path> --out public/client/maps/zone129_2048.jpg",
      );
      process.exit(0);
    }
  }

  if (!Number.isFinite(args.zone)) {
    throw new Error("--zone must be a numeric zone ID");
  }

  return args;
}

function inflateMpk(mpkPath) {
  const bytes = fs.readFileSync(mpkPath);
  if (bytes.slice(0, 4).toString("ascii") !== "MPAK") {
    throw new Error(`Invalid MPK magic in ${mpkPath}`);
  }

  let offset = 5;
  const archiveHeader = Buffer.from(bytes.slice(offset, offset + 16));
  for (let i = 0; i < archiveHeader.length; i++) archiveHeader[i] ^= i;
  offset += 16;

  const directorySize = archiveHeader.readUInt32LE(4);
  const nameSize = archiveHeader.readUInt32LE(8);
  const fileCount = archiveHeader.readUInt32LE(12);

  offset += nameSize;
  const directory = zlib.inflateSync(
    bytes.slice(offset, offset + directorySize),
  );
  offset += directorySize;

  const files = new Map();
  let fileOffset = offset;
  for (let i = 0; i < fileCount; i++) {
    const header = directory.slice(i * 0x11c, (i + 1) * 0x11c);
    const name = header.slice(0, 256).toString("utf8").replace(/\0.*$/s, "");
    const compressedSize = header.readUInt32LE(276);
    const data = zlib.inflateSync(
      bytes.slice(fileOffset, fileOffset + compressedSize),
    );
    files.set(name.toLowerCase(), data);
    fileOffset += compressedSize;
  }

  return files;
}

function getText(files, name) {
  const data = files.get(name.toLowerCase());
  if (!data) throw new Error(`MPK is missing ${name}`);
  return data.toString("utf8").replace(/\r/g, "");
}

function normalizeChunkArchiveName(chunkName) {
  return chunkName.replace(/\.nif$/i, ".npk").toLowerCase();
}

function findCaseInsensitiveFile(dir, fileName) {
  const desired = fileName.toLowerCase();
  const entries = fs.readdirSync(dir, { withFileTypes: true });
  const match = entries.find(
    (entry) => entry.isFile() && entry.name.toLowerCase() === desired,
  );
  return match ? path.join(dir, match.name) : null;
}

function readChunkNifBytes(zonesDir, chunkName) {
  const dnifsDir = path.join(zonesDir, "Dnifs");
  const archiveName = normalizeChunkArchiveName(chunkName);
  const archivePath = findCaseInsensitiveFile(dnifsDir, archiveName);
  if (!archivePath) return null;

  const files = inflateMpk(archivePath);
  const exact = files.get(chunkName.toLowerCase());
  if (exact) return exact;

  const nifEntry = [...files.entries()].find(([name]) => name.endsWith(".nif"));
  return nifEntry?.[1] ?? null;
}

function scanNifVertices(bytes) {
  const signature = Buffer.from("NiTriShapeData", "ascii");
  const vertices = [];
  let offset = 0;

  while (offset >= 0 && offset < bytes.length) {
    const index = bytes.indexOf(signature, offset);
    if (index < 0) break;

    const dataOffset = index + signature.length;
    if (dataOffset + 3 < bytes.length) {
      const count = bytes.readUInt16LE(dataOffset);
      const hasVertices = bytes[dataOffset + 2];
      const vertexStart = dataOffset + 3;

      if (
        count > 0 &&
        count < 20000 &&
        hasVertices === 1 &&
        vertexStart + count * 12 <= bytes.length
      ) {
        for (let i = 0; i < count; i++) {
          const pos = vertexStart + i * 12;
          const x = bytes.readFloatLE(pos);
          const y = bytes.readFloatLE(pos + 4);
          const z = bytes.readFloatLE(pos + 8);
          if (
            [x, y, z].every(
              (value) => Number.isFinite(value) && Math.abs(value) < 100000,
            )
          ) {
            vertices.push({ x, y, z });
          }
        }
      }
    }

    offset = index + 1;
  }

  return vertices;
}

function scanNifTriangleMeshes(bytes) {
  const signature = Buffer.from("NiTriShapeData", "ascii");
  const meshes = [];
  let offset = 0;

  while (offset >= 0 && offset < bytes.length) {
    const index = bytes.indexOf(signature, offset);
    if (index < 0) break;

    const dataOffset = index + signature.length;
    if (dataOffset + 3 < bytes.length) {
      const count = bytes.readUInt16LE(dataOffset);
      const hasVertices = bytes[dataOffset + 2];
      const vertexStart = dataOffset + 3;

      if (
        count > 0 &&
        count < 20000 &&
        hasVertices === 1 &&
        vertexStart + count * 12 <= bytes.length
      ) {
        const transform = findNiTriShapeTransformBefore(bytes, index);
        const vertices = [];
        let ok = true;
        for (let i = 0; i < count; i++) {
          const pos = vertexStart + i * 12;
          const x = bytes.readFloatLE(pos);
          const y = bytes.readFloatLE(pos + 4);
          const z = bytes.readFloatLE(pos + 8);
          if (
            ![x, y, z].every(
              (value) => Number.isFinite(value) && Math.abs(value) < 100000,
            )
          ) {
            ok = false;
            break;
          }
          vertices.push(applyNifTransform({ x, y, z }, transform));
        }

        if (ok) {
          const projectMeshPoint = mapProjectionForVertices(vertices);
          const context = getNifShapeContext(bytes, index);
          if (!isWalkableMapSurface(context)) {
            offset = index + 1;
            continue;
          }

          const afterVertices = vertexStart + count * 12;
          const nextBlock = bytes.indexOf(
            Buffer.from("Ni", "ascii"),
            afterVertices,
          );
          const regionEnd =
            nextBlock > afterVertices
              ? nextBlock
              : Math.min(bytes.length, afterVertices + 12000);
          const region = bytes.slice(afterVertices, regionEnd);
          const triangles = [];

          for (let pos = 0; pos + 12 < region.length; pos++) {
            const triCount = region.readUInt16LE(pos);
            const pointCount = region.readUInt32LE(pos + 2);
            if (triCount <= 0 || triCount > 5000 || pointCount !== triCount * 3)
              continue;
            if (pos + 6 + pointCount * 2 > region.length) continue;

            const indices = [];
            let valid = true;
            for (let i = 0; i < pointCount; i++) {
              const vertexIndex = region.readUInt16LE(pos + 6 + i * 2);
              if (vertexIndex >= vertices.length) {
                valid = false;
                break;
              }
              indices.push(vertexIndex);
            }
            if (!valid) continue;

            for (let i = 0; i < indices.length; i += 3) {
              const a = vertices[indices[i]];
              const b = vertices[indices[i + 1]];
              const c = vertices[indices[i + 2]];
              const pa = projectMeshPoint(a);
              const pb = projectMeshPoint(b);
              const pc = projectMeshPoint(c);
              const area =
                Math.abs(
                  (pb.x - pa.x) * (pc.y - pa.y) - (pb.y - pa.y) * (pc.x - pa.x),
                ) / 2;
              if (area > 80) {
                triangles.push([pa, pb, pc]);
              }
            }
            break;
          }

          meshes.push({
            vertices: vertices.map(projectMeshPoint),
            triangles,
            context,
          });
        }
      }
    }

    offset = index + 1;
  }

  return meshes;
}

function mapProjectionForVertices(vertices) {
  const extent = (axis) =>
    Math.max(...vertices.map((vertex) => vertex[axis])) -
    Math.min(...vertices.map((vertex) => vertex[axis]));
  const extents = [
    ["x", extent("x")],
    ["y", extent("y")],
    ["z", extent("z")],
  ].sort((a, b) => a[1] - b[1]);
  const flatAxis = extents[0][0];
  if (flatAxis === "x") return (point) => ({ x: point.y, y: point.z });
  if (flatAxis === "y") return (point) => ({ x: point.x, y: point.z });
  return (point) => ({ x: point.x, y: point.y });
}

function getNifShapeContext(bytes, dataIndex) {
  const text = bytes
    .slice(Math.max(0, dataIndex - 560), dataIndex)
    .toString("latin1")
    .replace(/[^\x20-\x7e]+/g, "|")
    .replace(/\|+/g, "|");
  const tokens = text
    .split("|")
    .map((token) => token.trim().toLowerCase())
    .filter((token) => token.length >= 3 && token.length < 80);
  const meaningful = tokens.filter(
    (token) =>
      /\.(?:tga|dds|bmp)$/.test(token) ||
      /(?:floor|path|plank|mud|stone|wall|side|ceil|cwil|portal|bound|collid|torch|column|beam|vine|rock|material #\d+|cave|hall|room|ramp|tube|geosphere)/.test(
        token,
      ),
  );
  return meaningful.slice(-8).join(" ");
}

function isWalkableMapSurface(context) {
  if (!context) return false;
  if (
    /(?:portal|bound|collid|material #24|torch|column|beam|vine|wall|sides|ceiling|cwiling|ceil|rockywall|stalag)/.test(
      context,
    )
  ) {
    return false;
  }
  return /(?:floor|cavefloor|bcavefloor|bd1cavepath|path|plank|bmarshplank|db1flagfloor|hdrymud)/.test(
    context,
  );
}

function findNiTriShapeTransformBefore(bytes, dataIndex) {
  const signature = Buffer.from("NiTriShape", "ascii");
  let offset = 0;
  let transform = null;

  while (offset >= 0 && offset < dataIndex) {
    const index = bytes.indexOf(signature, offset);
    if (index < 0 || index >= dataIndex) break;
    if (
      bytes.slice(index, index + "NiTriShapeData".length).toString("ascii") ===
      "NiTriShapeData"
    ) {
      offset = index + 1;
      continue;
    }

    const blockStart = index - 4;
    try {
      let cursor = blockStart + 4 + "NiTriShape".length;
      const nameLength = bytes.readUInt32LE(cursor);
      cursor += 4 + nameLength;
      cursor += 8;
      cursor += 2;
      const translation = {
        x: bytes.readFloatLE(cursor),
        y: bytes.readFloatLE(cursor + 4),
        z: bytes.readFloatLE(cursor + 8),
      };
      cursor += 12;
      const rotation = [];
      for (let i = 0; i < 9; i++) {
        rotation.push(bytes.readFloatLE(cursor));
        cursor += 4;
      }
      const scale = bytes.readFloatLE(cursor);
      if (
        [translation.x, translation.y, translation.z, scale, ...rotation].every(
          (value) => Number.isFinite(value),
        )
      ) {
        transform = { translation, rotation, scale };
      }
    } catch {
      // Ignore malformed false-positive text matches.
    }

    offset = index + 1;
  }

  return transform;
}

function applyNifTransform(point, transform) {
  if (!transform) return point;
  const { translation, rotation, scale } = transform;
  return {
    x:
      translation.x +
      scale *
        (rotation[0] * point.x + rotation[1] * point.y + rotation[2] * point.z),
    y:
      translation.y +
      scale *
        (rotation[3] * point.x + rotation[4] * point.y + rotation[5] * point.z),
    z:
      translation.z +
      scale *
        (rotation[6] * point.x + rotation[7] * point.y + rotation[8] * point.z),
  };
}

function scanNifPortalNodes(bytes) {
  const portals = new Map();
  const portalPattern = /portal(\d+)/gi;
  const text = bytes.toString("latin1");
  let match;

  while ((match = portalPattern.exec(text))) {
    const portalNumber = Number(match[1]);
    const nameEnd = match.index + match[0].length;
    const transformOffset = nameEnd + 10;
    if (!Number.isFinite(portalNumber) || transformOffset + 12 > bytes.length)
      continue;

    const x = bytes.readFloatLE(transformOffset);
    const y = bytes.readFloatLE(transformOffset + 4);
    const z = bytes.readFloatLE(transformOffset + 8);
    if (
      [x, y, z].every(
        (value) => Number.isFinite(value) && Math.abs(value) < 20000,
      )
    ) {
      portals.set(portalNumber, { x, y: z, z: y });
    }
  }

  return portals;
}

function convexHull(points) {
  if (points.length <= 3) return points;
  const sorted = [...points]
    .sort((a, b) => (a.x === b.x ? a.y - b.y : a.x - b.x))
    .filter(
      (point, index, array) =>
        index === 0 ||
        point.x !== array[index - 1].x ||
        point.y !== array[index - 1].y,
    );

  const cross = (o, a, b) =>
    (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
  const lower = [];
  for (const point of sorted) {
    while (
      lower.length >= 2 &&
      cross(lower[lower.length - 2], lower[lower.length - 1], point) <= 0
    )
      lower.pop();
    lower.push(point);
  }

  const upper = [];
  for (let i = sorted.length - 1; i >= 0; i--) {
    const point = sorted[i];
    while (
      upper.length >= 2 &&
      cross(upper[upper.length - 2], upper[upper.length - 1], point) <= 0
    )
      upper.pop();
    upper.push(point);
  }

  return lower.slice(0, -1).concat(upper.slice(0, -1));
}

function loadChunkFootprints(zonesDir, chunks) {
  const footprints = new Map();
  for (const chunk of chunks) {
    const nifBytes = readChunkNifBytes(zonesDir, chunk);
    if (!nifBytes) continue;
    const meshes = scanNifTriangleMeshes(nifBytes);
    const portals = scanNifPortalNodes(nifBytes);
    const triangles = meshes.flatMap((mesh) => mesh.triangles);
    const meshHulls = meshes
      .filter(
        (mesh) => mesh.triangles.length === 0 && mesh.vertices.length >= 3,
      )
      .map((mesh) => convexHull(mesh.vertices))
      .filter((meshHull) => meshHull.length >= 3);
    const footprintPoints = [...triangles.flat(), ...meshHulls.flat()];
    const bounds =
      footprintPoints.length > 0
        ? {
            minX: Math.min(...footprintPoints.map((point) => point.x)),
            maxX: Math.max(...footprintPoints.map((point) => point.x)),
            minY: Math.min(...footprintPoints.map((point) => point.y)),
            maxY: Math.max(...footprintPoints.map((point) => point.y)),
          }
        : null;
    if (footprintPoints.length >= 3) {
      footprints.set(chunk.toLowerCase(), {
        meshHulls,
        triangles,
        portals,
        bounds,
      });
    }
  }
  return footprints;
}

function parseChunks(text) {
  return text
    .split("\n")
    .map((line) => line.trim())
    .filter(Boolean);
}

function parsePlaces(text, chunks) {
  return text
    .split("\n")
    .map((line, index) => {
      const parts = line
        .split(",")
        .map((part) => part.trim())
        .filter(Boolean);
      if (parts.length < 8) return null;
      const chunkId = Number(parts[0]);
      return {
        index,
        chunkId,
        name: chunks[chunkId] ?? `chunk ${chunkId}`,
        x: Number(parts[1]),
        y: Number(parts[2]),
        z: Number(parts[3]),
        angle: Number(parts[4]),
      };
    })
    .filter(Boolean);
}

function parsePortals(text) {
  return text
    .split("\n")
    .map((line) => line.trim())
    .filter(Boolean)
    .slice(1)
    .map((line) => line.split(",").map((part) => Number(part.trim())))
    .filter((parts) => parts.length >= 4 && parts.every(Number.isFinite))
    .map(([from, fromPortal, to, toPortal]) => ({
      from,
      fromPortal,
      to,
      toPortal,
    }));
}

function parseZoneJumps(text) {
  return text
    .split("\n")
    .map((line) => line.trim())
    .filter((line) => line && !line.startsWith(";"))
    .map((line) => line.split(",").map((part) => part.trim()))
    .filter((parts) => parts.length >= 9)
    .map((parts) => ({
      id: Number(parts[0]),
      name: parts[1],
      placeIndex: Number(parts[8]),
    }))
    .filter((jump) => Number.isFinite(jump.placeIndex));
}

function xmlEscape(value) {
  return String(value)
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

function clusterLevels(places) {
  const sorted = [...places.map((place) => place.z)].sort((a, b) => a - b);
  const clusters = [];

  for (const z of sorted) {
    const last = clusters.at(-1);
    if (last && Math.abs(last.avg - z) <= 20) {
      last.values.push(z);
      last.avg =
        last.values.reduce((sum, value) => sum + value, 0) / last.values.length;
    } else {
      clusters.push({ values: [z], avg: z });
    }
  }

  return clusters.map((cluster, index) => ({
    id: `level-${index}`,
    value: Math.round(cluster.avg),
    label:
      Math.min(...cluster.values) === Math.max(...cluster.values)
        ? String(Math.round(cluster.avg))
        : `${Math.round(Math.min(...cluster.values))}/${Math.round(Math.max(...cluster.values))}`,
  }));
}

function levelFor(z, levels) {
  return levels.reduce((best, level) => {
    if (!best) return level;
    return Math.abs(level.value - z) < Math.abs(best.value - z) ? level : best;
  }, null);
}

function transformLocalPoint(place, point) {
  const cos = Math.cos(place.angle);
  const sin = Math.sin(place.angle);
  return {
    x: place.x + point.x * cos - point.y * sin,
    y: place.y + point.x * sin + point.y * cos,
  };
}

function rotatePoint(point, angle) {
  const cos = Math.cos(angle);
  const sin = Math.sin(angle);
  return {
    x: point.x * cos - point.y * sin,
    y: point.x * sin + point.y * cos,
  };
}

function buildSvg({ zone, places, portals, zoneJumps, footprints }) {
  const footprintWorldPoints = places.flatMap((place) => {
    const footprint = footprints.get(place.name.toLowerCase());
    if (!footprint) return [{ x: place.x, y: place.y }];
    const points = [
      ...footprint.triangles.flat(),
      ...footprint.meshHulls.flat(),
    ];
    if (points.length === 0) return [{ x: place.x, y: place.y }];
    return points.map((point) => transformLocalPoint(place, point));
  });
  const minX = Math.min(...footprintWorldPoints.map((p) => p.x));
  const maxX = Math.max(...footprintWorldPoints.map((p) => p.x));
  const minY = Math.min(...footprintWorldPoints.map((p) => p.y));
  const maxY = Math.max(...footprintWorldPoints.map((p) => p.y));
  const zLevels = clusterLevels(places);
  const zColor = new Map(
    zLevels.map((level, i) => [
      level.id,
      FLOOR_COLORS[i % FLOOR_COLORS.length],
    ]),
  );
  const zBandSummary = zLevels
    .map(
      (level) =>
        `${level.label}:${places.filter((place) => levelFor(place.z, zLevels).id === level.id).length}`,
    )
    .join(" ");

  const width = maxX - minX || 1;
  const height = maxY - minY || 1;
  const scale = Math.min(
    (CANVAS_SIZE - MAP_PAD * 2) / width,
    (CANVAS_SIZE - MAP_PAD * 2 - TITLE_H) / height,
  );

  const project = (place) => ({
    x: MAP_PAD + (place.x - minX) * scale,
    y: TITLE_H + MAP_PAD + (maxY - place.y) * scale,
  });
  const projectPoint = (point) => ({
    x: MAP_PAD + (point.x - minX) * scale,
    y: TITLE_H + MAP_PAD + (maxY - point.y) * scale,
  });

  const byIndex = new Map(places.map((place) => [place.index, place]));
  const uniqueEdges = new Map();
  const degree = new Map(places.map((place) => [place.index, 0]));
  for (const portal of portals) {
    if (!byIndex.has(portal.from) || !byIndex.has(portal.to)) continue;
    const key = [portal.from, portal.to].sort((a, b) => a - b).join("-");
    uniqueEdges.set(key, portal);
  }
  for (const edge of uniqueEdges.values()) {
    degree.set(edge.from, (degree.get(edge.from) ?? 0) + 1);
    degree.set(edge.to, (degree.get(edge.to) ?? 0) + 1);
  }

  const jumpIndexes = new Map(zoneJumps.map((jump) => [jump.placeIndex, jump]));
  const portalWorldPoint = (place, portalId) => {
    const local = footprints
      .get(place.name.toLowerCase())
      ?.portals?.get(portalId);
    if (!local) return null;
    const rotated = rotatePoint(local, place.angle);
    return { x: place.x + rotated.x, y: place.y + rotated.y };
  };

  const edgeSvg = [...uniqueEdges.values()]
    .map((edge) => {
      const from = byIndex.get(edge.from);
      const to = byIndex.get(edge.to);
      const fromPortal = portalWorldPoint(from, edge.fromPortal);
      const toPortal = portalWorldPoint(to, edge.toPortal);
      if (!fromPortal || !toPortal) return "";
      const a = projectPoint(fromPortal);
      const b = projectPoint(toPortal);
      const sameLevel = Math.abs(from.z - to.z) < 10;
      const worldDistance = Math.hypot(
        fromPortal.x - toPortal.x,
        fromPortal.y - toPortal.y,
      );
      if (!sameLevel || worldDistance > 1400) return "";
      return `<line x1="${a.x.toFixed(2)}" y1="${a.y.toFixed(2)}" x2="${b.x.toFixed(2)}" y2="${b.y.toFixed(2)}" stroke="white" stroke-width="54"/>`;
    })
    .join("\n");

  const placeGeometrySvg = (place, fill = "white", opacity = 1) => {
    const footprint = footprints.get(place.name.toLowerCase());
    if (!footprint) return "";
    if (footprint.triangles.length > 0) {
      const triangleSvg = footprint.triangles
        .map((triangle) => {
          const points = triangle.map((point) =>
            projectPoint(transformLocalPoint(place, point)),
          );
          const d = points
            .map(
              (point, index) =>
                `${index === 0 ? "M" : "L"}${point.x.toFixed(2)},${point.y.toFixed(2)}`,
            )
            .join(" ");
          return `<path d="${d} Z" fill="${fill}" fill-opacity="${opacity}" stroke="${fill}" stroke-opacity="${opacity}" stroke-width="1.25"/>`;
        })
        .join("\n");
      const hullSvg = footprint.meshHulls
        .map((meshHull) => {
          const points = meshHull.map((point) =>
            projectPoint(transformLocalPoint(place, point)),
          );
          const d = points
            .map(
              (point, index) =>
                `${index === 0 ? "M" : "L"}${point.x.toFixed(2)},${point.y.toFixed(2)}`,
            )
            .join(" ");
          return `<path d="${d} Z" fill="${fill}" fill-opacity="${opacity}" stroke="${fill}" stroke-opacity="${opacity}" stroke-width="1.25"/>`;
        })
        .join("\n");
      return `${triangleSvg}\n${hullSvg}`;
    }
    return "";
  };

  const layeredFootprintSvg = zLevels
    .map((level, index) => {
      const floorPlaces = places.filter(
        (place) => levelFor(place.z, zLevels).id === level.id,
      );
      const opacity = (0.62 + index * 0.04).toFixed(2);
      return `<g opacity="${opacity}">${floorPlaces.map((place) => placeGeometrySvg(place, "#d9e4e2", 1)).join("\n")}</g>`;
    })
    .join("\n");

  const exitSvg = places
    .map((place) => {
      const p = project(place);
      const jump = jumpIndexes.get(place.index);
      return jump
        ? `<g transform="translate(${p.x.toFixed(2)} ${p.y.toFixed(2)})">
              <path d="M-26,-20 H26 L0,24 Z" fill="#9f1f32" stroke="#f2c0ca" stroke-width="5"/>
            </g>`
        : "";
    })
    .join("\n");

  return `<?xml version="1.0" encoding="UTF-8"?>
<svg xmlns="http://www.w3.org/2000/svg" width="${CANVAS_SIZE}" height="${CANVAS_SIZE}" viewBox="0 0 ${CANVAS_SIZE} ${CANVAS_SIZE}">
  <defs>
    <filter id="stoneNoise">
      <feTurbulence type="fractalNoise" baseFrequency="0.026" numOctaves="4" seed="129"/>
      <feColorMatrix type="matrix" values="0.16 0 0 0 0  0 0.14 0 0 0  0 0 0.12 0 0  0 0 0 0.18 0"/>
      <feBlend mode="overlay" in2="SourceGraphic"/>
    </filter>
    <radialGradient id="ground" cx="50%" cy="42%" r="75%">
      <stop offset="0%" stop-color="#2a211e"/>
      <stop offset="58%" stop-color="#1c1614"/>
      <stop offset="100%" stop-color="#0d0a09"/>
    </radialGradient>
    ${zLevels
      .map(
        (
          level,
        ) => `<radialGradient id="floorGradient-${level.id}" cx="42%" cy="35%" r="78%">
      <stop offset="0%" stop-color="#8c9492"/>
      <stop offset="44%" stop-color="${zColor.get(level.id)}"/>
      <stop offset="100%" stop-color="#3e4646"/>
    </radialGradient>`,
      )
      .join("\n")}
    <filter id="softShadow" x="-20%" y="-20%" width="140%" height="140%">
      <feDropShadow dx="0" dy="8" stdDeviation="6" flood-color="#000000" flood-opacity="0.7"/>
    </filter>
    <filter id="innerRough">
      <feTurbulence type="fractalNoise" baseFrequency="0.075" numOctaves="4" seed="42"/>
      <feColorMatrix type="saturate" values="0"/>
      <feComponentTransfer><feFuncA type="table" tableValues="0 0.09"/></feComponentTransfer>
      <feBlend mode="multiply" in2="SourceGraphic"/>
    </filter>
    <filter id="outerDungeonShadow" x="-20%" y="-20%" width="140%" height="140%">
      <feGaussianBlur in="SourceAlpha" stdDeviation="11"/>
      <feOffset dx="0" dy="8"/>
      <feColorMatrix type="matrix" values="
        0 0 0 0 0
        0 0 0 0 0
        0 0 0 0 0
        0 0 0 0.82 0"/>
      <feMerge>
        <feMergeNode/>
        <feMergeNode in="SourceGraphic"/>
      </feMerge>
    </filter>
    <radialGradient id="dungeonGrey" cx="46%" cy="39%" r="82%">
      <stop offset="0%" stop-color="#8f9998"/>
      <stop offset="54%" stop-color="#687171"/>
      <stop offset="100%" stop-color="#50595a"/>
    </radialGradient>
  </defs>

  <rect width="2048" height="2048" fill="url(#ground)"/>
  <g filter="url(#stoneNoise)"><rect width="2048" height="2048" fill="#1e1a19"/></g>
  <rect x="24" y="24" width="2000" height="2000" fill="none" stroke="#553a24" stroke-width="18" opacity="0.82"/>
  <rect x="46" y="46" width="1956" height="1956" fill="none" stroke="#070606" stroke-width="5" opacity="0.9"/>
  <metadata>zone ${zone}; rendered floor bands ${xmlEscape(zBandSummary)}</metadata>

  <g transform="rotate(180 1024 1024)">
    <g filter="url(#outerDungeonShadow)">
      <g>
        ${layeredFootprintSvg}
      </g>
    </g>
    <g>${exitSvg}</g>
  </g>
</svg>`;
}

async function renderJpeg(svg, outPath) {
  const { chromium } = await import("playwright");
  const browser = await chromium.launch();
  const page = await browser.newPage({
    viewport: { width: CANVAS_SIZE, height: CANVAS_SIZE },
    deviceScaleFactor: 1,
  });
  await page.setContent(
    `<body style="margin:0;background:#3d2819">${svg}</body>`,
  );
  await page.screenshot({ path: outPath, type: "jpeg", quality: 94 });
  await browser.close();
}

async function main() {
  const args = parseArgs(process.argv);
  const zoneDir = path.join(
    args.zonesDir,
    `zone${String(args.zone).padStart(3, "0")}`,
  );
  const mpkPath = path.join(zoneDir, `dat${args.zone}.mpk`);

  const files = inflateMpk(mpkPath);
  const chunks = parseChunks(getText(files, "dungeon.chunk"));
  const places = parsePlaces(getText(files, "dungeon.place"), chunks);
  const portals = parsePortals(getText(files, "portals.csv"));
  const zoneJumps = parseZoneJumps(getText(files, "ZONEJUMP.csv"));
  const footprints = loadChunkFootprints(args.zonesDir, chunks);
  const renderPlaces = places.filter(
    (place) =>
      (args.zMin === null || place.z >= args.zMin) &&
      (args.zMax === null || place.z <= args.zMax),
  );
  const renderIndexes = new Set(renderPlaces.map((place) => place.index));
  const renderPortals = portals.filter(
    (portal) => renderIndexes.has(portal.from) && renderIndexes.has(portal.to),
  );
  const renderZoneJumps = zoneJumps.filter((jump) =>
    renderIndexes.has(jump.placeIndex),
  );
  const svg = buildSvg({
    zone: args.zone,
    places: renderPlaces,
    portals: renderPortals,
    zoneJumps: renderZoneJumps,
    footprints,
  });

  fs.mkdirSync(path.dirname(args.svgOut), { recursive: true });
  fs.mkdirSync(path.dirname(args.out), { recursive: true });
  fs.writeFileSync(args.svgOut, svg, "utf8");
  await renderJpeg(svg, args.out);

  console.log(
    JSON.stringify(
      {
        zone: args.zone,
        chunks: chunks.length,
        placements: places.length,
        renderedPlacements: renderPlaces.length,
        portals: portals.length,
        renderedPortals: renderPortals.length,
        zoneJumps: zoneJumps.length,
        renderedZoneJumps: renderZoneJumps.length,
        footprints: footprints.size,
        jpg: path.resolve(args.out),
        svg: path.resolve(args.svgOut),
      },
      null,
      2,
    ),
  );
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
