"""
Generates the static BT Map fog regions: 25-30 natural looking regions per overworld zone.

Run once (the output is committed and the server embeds it; regenerate only when the world changes):

    python tools/map-regions/generate_map_regions.py --client C:/games/btnew --db-password <pw>

Inputs
  - client zones/zoneNNN/dat*.mpk: terrain.pcx + offset.pcx (heights), water.pcx + sector.dat
    (rivers and lakes), fixtures.csv + nifs.csv (buildings, tents, walls, keeps)
  - database: area (towns, forts, villages), mob (hostile spawns for camps, realm NPCs for
    settlements, exploration areas only for naming)

How a zone is cut
  1. Anchors: every town/fort area, every cluster of buildings (a farmstead, a camp of tents and huts,
     a keep) and every dense mob camp that has structures. Each anchor owns a core disc, so a town is
     never split between regions.
  2. Filler seeds by farthest point sampling until the zone has its target count (25-30).
  3. Regions grow from the seeds with a multi source Dijkstra over the height map. Climbing a slope
     and crossing a shoreline are expensive, so borders settle on ridges, rivers and lake shores, and a
     low frequency noise term keeps the remaining borders from being straight Voronoi lines.
  4. Clean up (one connected piece per region, tiny regions merged), smooth at 2x resolution, trace
     and simplify the outlines.

Output: GameServer/blackthorn/mapfog/map_regions.json
"""

import argparse
import heapq
import json
import math
import os
import re
import struct
import subprocess
import sys
import zlib
from collections import defaultdict, deque

import numpy as np
from PIL import Image
from scipy import ndimage

ZONE_UNITS = 65536
GRID = 256  # terrain resolution, 256 units per cell
CELL = ZONE_UNITS // GRID
FINE = 512  # smoothing / tracing resolution
REGIONS = (239, 240, 241)
SKIP_ZONES = {240}  # "Wilton": a housing copy laid over West Svealand

BUILDING_WORDS = re.compile(
    r"house|hut|tent|tower|keep|fort|wall|gate|inn|stable|smith|shop|cabin|barn|church|abbey|"
    r"temple|chapel|mill|shack|camp|ruin|hall|lodge|cottage|farm|shed|hovel|well|guard|market|"
    r"tavern|bank|castle|faste|caer|dun |shrine|stone circle|longhouse|dwelling|building|home|"
    r"bldg|outpost|portal|tomb|crypt|monolith|statue|altar|palisade|fence|dock|pier",
    re.I,
)


# ----------------------------------------------------------------------------- client data

def read_mpk(path):
    b = open(path, "rb").read()
    if b[:4] != b"MPAK":
        raise ValueError(f"{path}: not an MPAK archive")
    header = bytes(b[5 + i] ^ i for i in range(16))
    count = struct.unpack("<4I", header)[3]
    p = 21
    d = zlib.decompressobj()
    d.decompress(b[p:])
    p = len(b) - len(d.unused_data)
    d = zlib.decompressobj()
    directory = d.decompress(b[p:])
    data0 = len(b) - len(d.unused_data)
    out = {}
    for i in range(count):
        e = directory[i * 284:(i + 1) * 284]
        name = e[:256].split(b"\0")[0].decode("latin1").lower()
        _, _, _, _, off, csize, _ = struct.unpack("<7I", e[256:284])
        out[name] = zlib.decompress(b[data0 + off:data0 + off + csize])
    return out


def parse_ini(text):
    sections = {}
    current = None
    for line in text.splitlines():
        line = line.strip()
        if not line or line.startswith(";"):
            continue
        if line.startswith("[") and line.endswith("]"):
            current = sections.setdefault(line[1:-1].lower(), {})
            continue
        if current is not None and "=" in line:
            k, v = line.split("=", 1)
            current[k.strip().lower()] = v.strip()
    return sections


def load_pcx(data):
    import io
    return np.array(Image.open(io.BytesIO(data)).convert("L"), dtype=np.float32)


def load_zone_client(client_dir, zone_id):
    folder = os.path.join(client_dir, "zones", f"zone{zone_id:03d}")
    archive = os.path.join(folder, f"dat{zone_id:03d}.mpk")
    files = read_mpk(archive)
    sector = parse_ini(files["sector.dat"].decode("latin1"))
    terrain = sector.get("terrain", {})
    scale = float(terrain.get("scalefactor", 1))
    offset_factor = float(terrain.get("offsetfactor", 0))
    height = load_pcx(files["terrain.pcx"]) * scale + load_pcx(files["offset.pcx"]) * offset_factor
    if height.shape != (GRID, GRID):
        height = np.array(Image.fromarray(height).resize((GRID, GRID), Image.BILINEAR))

    water = np.zeros((GRID, GRID), dtype=bool)
    if "water.pcx" in files:
        index = load_pcx(files["water.pcx"])
        if index.shape != (GRID, GRID):
            index = np.array(Image.fromarray(index).resize((GRID, GRID), Image.NEAREST))
        levels = {}
        for name, values in sector.items():
            m = re.match(r"river(\d+)$", name)
            if m and "height" in values:
                levels[int(m.group(1))] = float(values["height"])
        for idx, level in levels.items():
            water |= (index == idx) & (height < level)
        if not levels:
            water = index != 255

    structures = []
    nif_names = {}
    ambient = set()
    if "nifs.csv" in files:
        for row in files["nifs.csv"].decode("latin1").splitlines()[2:]:
            cols = row.split(",")
            if len(cols) < 4 or not cols[0].strip().isdigit():
                continue
            nif = int(cols[0])
            nif_names[nif] = (cols[1] + " " + cols[2]).strip()
            if cols[3].strip() == "1":
                ambient.add(nif)
    if "fixtures.csv" in files:
        for row in files["fixtures.csv"].decode("latin1").splitlines()[2:]:
            cols = row.split(",")
            if len(cols) < 8 or not cols[1].strip().isdigit():
                continue
            nif = int(cols[1])
            if nif in ambient:
                continue
            name = cols[2] + " " + nif_names.get(nif, "")
            if not BUILDING_WORDS.search(name):
                continue
            try:
                x, y = float(cols[3]), float(cols[4])
            except ValueError:
                continue
            if 0 <= x < ZONE_UNITS and 0 <= y < ZONE_UNITS:
                structures.append((x, y, cols[2].strip()))
    return height, water, structures


# ----------------------------------------------------------------------------- database

def mysql(args, sql):
    cmd = [args.mysql, f"-u{args.db_user}", f"-p{args.db_password}", "-h", args.db_host, "-N", "-B", args.db, "-e", sql]
    out = subprocess.run(cmd, check=True, capture_output=True, text=True, encoding="utf-8", errors="replace").stdout
    return [line.split("\t") for line in out.splitlines() if line]


def load_db(args):
    zones = {}
    for zid, rid, name, ox, oy, w, h in mysql(args, f"select ZoneID,RegionID,Name,OffsetX,OffsetY,Width,Height from zones where RegionID in ({','.join(map(str, REGIONS))})"):
        zid = int(zid)
        if zid in SKIP_ZONES:
            continue
        zones[zid] = dict(id=zid, region=int(rid), name=name, x0=int(ox) * 8192, y0=int(oy) * 8192,
                          w=int(w) * 8192, h=int(h) * 8192, areas=[], hostile=[], realm=[], explore=[])

    def zone_of(region, x, y):
        for z in zones.values():
            if z["region"] == region and z["x0"] <= x < z["x0"] + z["w"] and z["y0"] <= y < z["y0"] + z["h"]:
                return z
        return None

    regions = ",".join(map(str, REGIONS))
    for desc, x, y, r, region in mysql(args, f"select Description,X,Y,Radius,Region from area where Region in ({regions})"):
        z = zone_of(int(region), int(x), int(y))
        if z:
            z["areas"].append((int(x) - z["x0"], int(y) - z["y0"], max(int(r), 600), desc.strip()))
    rows = mysql(args, f"select Name,X,Y,Realm,ClassType,AggroRange,Region from mob where Region in ({regions})")
    for name, x, y, realm, cls, aggro, region in rows:
        z = zone_of(int(region), int(x), int(y))
        if not z:
            continue
        p = (int(x) - z["x0"], int(y) - z["y0"])
        if "xplorat" in (cls or "").lower():
            z["explore"].append((p[0], p[1], int(aggro), name.strip()))
        elif int(realm) == 0:
            z["hostile"].append(p)
        else:
            z["realm"].append(p)
    return zones


# ----------------------------------------------------------------------------- clustering

def clusters(points, eps):
    """Single linkage clusters of 2D points (a list of index lists)."""
    if not points:
        return []
    pts = np.array([(p[0], p[1]) for p in points], dtype=np.float64)
    cell = {}
    for i, (x, y) in enumerate(pts):
        cell.setdefault((int(x // eps), int(y // eps)), []).append(i)
    seen = np.zeros(len(pts), dtype=bool)
    out = []
    for i in range(len(pts)):
        if seen[i]:
            continue
        seen[i] = True
        group = [i]
        queue = deque([i])
        while queue:
            j = queue.popleft()
            cx, cy = int(pts[j][0] // eps), int(pts[j][1] // eps)
            for dx in (-1, 0, 1):
                for dy in (-1, 0, 1):
                    for k in cell.get((cx + dx, cy + dy), ()):
                        if not seen[k] and (pts[k][0] - pts[j][0]) ** 2 + (pts[k][1] - pts[j][1]) ** 2 <= eps * eps:
                            seen[k] = True
                            group.append(k)
                            queue.append(k)
        out.append(group)
    return out


# ----------------------------------------------------------------------------- noise

def value_noise(seed, size, period):
    rng = np.random.default_rng(seed)
    n = size // period + 2
    coarse = rng.random((n, n)).astype(np.float32)
    return np.array(Image.fromarray(coarse).resize((size + 2 * period, size + 2 * period), Image.BICUBIC))[period:period + size, period:period + size]


# ----------------------------------------------------------------------------- one zone

def target_count(zone_id):
    return 25 + (zone_id * 7 + 3) % 6  # 25..30, fixed per zone


def build_zone(zone, height, water, structures, log):
    zid = zone["id"]
    rng = np.random.default_rng(1000 + zid)
    target = target_count(zid)

    # --- anchors: (x, y, core radius, kind, name, weight)
    anchors = []
    for x, y, r, name in zone["areas"]:
        if 0 <= x < ZONE_UNITS and 0 <= y < ZONE_UNITS:
            anchors.append(dict(x=x, y=y, r=max(2200, r * 1.35), kind="town", name=name, weight=1000 + r))

    def near_anchor(x, y, extra):
        for a in anchors:
            if math.hypot(a["x"] - x, a["y"] - y) < a["r"] + extra:
                return a
        return None

    # Realm NPC settlements the area table does not name (a merchant camp, a guard post).
    for group in clusters(zone["realm"], 900):
        if len(group) < 6:
            continue
        xs = [zone["realm"][i][0] for i in group]
        ys = [zone["realm"][i][1] for i in group]
        x, y = float(np.mean(xs)), float(np.mean(ys))
        extent = max(math.hypot(px - x, py - y) for px, py in zip(xs, ys))
        if not near_anchor(x, y, 2500):
            anchors.append(dict(x=x, y=y, r=min(4500, max(2000, extent + 800)), kind="town", name=None, weight=500 + len(group)))

    # Buildings: farmsteads, hamlets, tent camps, keeps.
    candidates = []
    for group in clusters(structures, 1700):
        if len(group) < 3:
            continue
        xs = [structures[i][0] for i in group]
        ys = [structures[i][1] for i in group]
        x, y = float(np.mean(xs)), float(np.mean(ys))
        extent = max(math.hypot(px - x, py - y) for px, py in zip(xs, ys))
        mobs = sum(1 for mx, my in zone["hostile"] if math.hypot(mx - x, my - y) < extent + 1500)
        candidates.append(dict(x=x, y=y, r=min(4000, max(1600, extent + 700)), kind="camp" if mobs >= 4 else "settlement",
                               name=None, weight=len(group) * 10 + mobs))

    # Mob camps without many fixtures but with a few structures nearby (tents, a hut, a fire).
    for group in clusters(zone["hostile"], 1100):
        if len(group) < 10:
            continue
        xs = [zone["hostile"][i][0] for i in group]
        ys = [zone["hostile"][i][1] for i in group]
        x, y = float(np.mean(xs)), float(np.mean(ys))
        extent = max(math.hypot(px - x, py - y) for px, py in zip(xs, ys))
        if extent > 5000:
            continue  # a spread out hunting ground, not a camp
        built = sum(1 for sx, sy, _ in structures if math.hypot(sx - x, sy - y) < extent + 1200)
        if built >= 1:
            candidates.append(dict(x=x, y=y, r=min(3500, max(1500, extent + 600)), kind="camp", name=None,
                                   weight=len(group) + built * 10))

    candidates.sort(key=lambda a: -a["weight"])
    max_anchors = target - 6  # leave room for open country
    for c in candidates:
        if len(anchors) >= max_anchors:
            break
        if not near_anchor(c["x"], c["y"], max(2500, c["r"])):
            anchors.append(c)

    if len(anchors) > max_anchors:
        towns = sorted([a for a in anchors if a["kind"] == "town"], key=lambda a: -a["weight"])
        anchors = towns[:max_anchors]

    # --- lakes and wide rivers get their own regions, so a shore is a border and not a cut line
    seeds = [dict(a) for a in anchors]
    parts, n = ndimage.label(water)
    for p in range(1, n + 1):
        body = parts == p
        size = int(body.sum())
        if size < GRID * GRID * 0.015:
            continue
        inside = ndimage.distance_transform_edt(body)
        count = int(np.clip(round(size / (GRID * GRID * 0.07)), 1, 3))
        picked = []
        for _ in range(count):
            score = inside.copy()
            for py, px in picked:
                score = np.minimum(score, np.hypot(*np.mgrid[0:GRID, 0:GRID] - np.array([py, px])[:, None, None]) * 0.5)
            py, px = np.unravel_index(int(np.argmax(score)), score.shape)
            if inside[py, px] < 3:
                break
            picked.append((py, px))
            seeds.append(dict(x=(px + 0.5) * CELL, y=(py + 0.5) * CELL, r=0, kind="water", name=None, weight=0))

    # --- filler seeds: farthest point sampling, land preferred
    cand = rng.random((4000, 2)) * ZONE_UNITS
    cand_water = np.array([water[min(GRID - 1, int(y // CELL)), min(GRID - 1, int(x // CELL))] for x, y in cand])
    edge = np.minimum.reduce([cand[:, 0], cand[:, 1], ZONE_UNITS - cand[:, 0], ZONE_UNITS - cand[:, 1]])
    while len(seeds) < target:
        if seeds:
            sx = np.array([s["x"] for s in seeds])
            sy = np.array([s["y"] for s in seeds])
            sr = np.array([s.get("r", 0) * 0.6 for s in seeds])
            d = np.sqrt((cand[:, None, 0] - sx[None]) ** 2 + (cand[:, None, 1] - sy[None]) ** 2) - sr[None]
            score = d.min(axis=1)
        else:
            score = np.full(len(cand), 1e9)
        score = score * np.where(cand_water, 0.2, 1.0) * np.clip(0.55 + edge / 9000, 0.55, 1.0)
        i = int(np.argmax(score))
        seeds.append(dict(x=float(cand[i, 0]), y=float(cand[i, 1]), r=0, kind="wild", name=None, weight=0))

    # --- growth
    gy, gx = np.gradient(height)
    slope = np.sqrt(gx * gx + gy * gy) / CELL  # rise per unit
    slope_term = np.clip(slope * 5.0, 0, 6.0)
    noise = value_noise(zid * 31 + 7, GRID, 28) * 1.6 + value_noise(zid * 17 + 3, GRID, 10) * 0.5
    cost = (1.0 + slope_term + noise).astype(np.float64)
    cost[water] = 0.8 + noise[water] * 0.3  # open water is flat; its bed's slope does not matter
    shore_penalty = 14.0

    label = np.full((GRID, GRID), -1, dtype=np.int32)
    dist = np.full((GRID, GRID), np.inf)
    heap = []
    yy, xx = np.mgrid[0:GRID, 0:GRID]
    cx = (xx + 0.5) * CELL
    cy = (yy + 0.5) * CELL
    for i, s in enumerate(seeds):
        r = max(s["r"], CELL * 0.75)
        d = np.hypot(cx - s["x"], cy - s["y"])
        core = d <= r
        if not core.any():
            core[min(GRID - 1, int(s["y"] // CELL)), min(GRID - 1, int(s["x"] // CELL))] = True
        # Cores start below zero, a bigger town claims ground first; nearer core wins ties.
        start = d / r - (2.0 if s["kind"] == "town" else 1.0)
        for py, px in zip(*np.nonzero(core)):
            v = start[py, px]
            if v < dist[py, px]:
                dist[py, px] = v
                label[py, px] = i
                heapq.heappush(heap, (v, int(py), int(px)))

    steps = [(-1, 0, 1.0), (1, 0, 1.0), (0, -1, 1.0), (0, 1, 1.0),
             (-1, -1, 1.4142), (-1, 1, 1.4142), (1, -1, 1.4142), (1, 1, 1.4142)]
    while heap:
        d, y, x = heapq.heappop(heap)
        if d > dist[y, x]:
            continue
        lab = label[y, x]
        for dy, dx, w in steps:
            ny, nx = y + dy, x + dx
            if ny < 0 or nx < 0 or ny >= GRID or nx >= GRID:
                continue
            step = w * 0.5 * (cost[y, x] + cost[ny, nx])
            if water[y, x] != water[ny, nx]:
                step += shore_penalty
            nd = d + step
            if nd < dist[ny, nx]:
                dist[ny, nx] = nd
                label[ny, nx] = lab
                heapq.heappush(heap, (nd, ny, nx))

    label = cleanup(label, seeds, log)
    return seeds, label


def neighbours_count(label, mask):
    """Counts of labels touching a mask (4-neighbour)."""
    grown = ndimage.binary_dilation(mask, structure=ndimage.generate_binary_structure(2, 1)) & ~mask
    vals, counts = np.unique(label[grown], return_counts=True)
    return {int(v): int(c) for v, c in zip(vals, counts) if v >= 0}


def cleanup(label, seeds, log):
    four = ndimage.generate_binary_structure(2, 1)
    # one connected piece per region
    for _ in range(3):
        changed = False
        for i in range(len(seeds)):
            parts, n = ndimage.label(label == i, structure=four)
            if n <= 1:
                continue
            sizes = ndimage.sum(np.ones_like(parts), parts, index=range(1, n + 1))
            keep = int(np.argmax(sizes)) + 1
            for p in range(1, n + 1):
                if p == keep:
                    continue
                piece = parts == p
                nb = neighbours_count(label, piece)
                nb.pop(i, None)
                if nb:
                    label[piece] = max(nb, key=nb.get)
                    changed = True
        if not changed:
            break

    # merge tiny regions (never towns) into the neighbour with the longest shared border
    total = label.size
    min_size = total * 0.009
    for i in range(len(seeds)):
        mask = label == i
        size = int(mask.sum())
        if size == 0 or size >= min_size or seeds[i]["kind"] == "town":
            continue
        nb = neighbours_count(label, mask)
        nb.pop(i, None)
        if nb:
            label[mask] = max(nb, key=nb.get)
            log(f"    merged tiny region {i} ({size} cells)")
    return label


# ----------------------------------------------------------------------------- outlines

def smooth_labels(label, count):
    """2x resolution labels with rounded borders (argmax of blurred one-hot masks)."""
    best = np.full((FINE, FINE), -1.0, dtype=np.float32)
    out = np.zeros((FINE, FINE), dtype=np.int32)
    for i in range(count):
        mask = (label == i).astype(np.float32)
        if not mask.any():
            continue
        up = np.array(Image.fromarray(mask).resize((FINE, FINE), Image.BILINEAR))
        up = ndimage.gaussian_filter(up, 1.6, mode="nearest")
        better = up > best
        best[better] = up[better]
        out[better] = i
    return out


def trace_rings(mask):
    """Closed boundary rings of a boolean mask, in pixel corner coordinates (outer CCW in y-down? sign used below)."""
    h, w = mask.shape
    padded = np.zeros((h + 2, w + 2), dtype=bool)
    padded[1:-1, 1:-1] = mask
    edges = defaultdict(list)
    # Directed edges with the region on the left: walk each cell border where the neighbour is outside.
    ys, xs = np.nonzero(mask)
    for y, x in zip(ys, xs):
        py, px = y + 1, x + 1
        if not padded[py - 1, px]:
            edges[(x + 1, y)].append((x, y))          # top edge, right -> left
        if not padded[py + 1, px]:
            edges[(x, y + 1)].append((x + 1, y + 1))  # bottom edge, left -> right
        if not padded[py, px - 1]:
            edges[(x, y)].append((x, y + 1))          # left edge, top -> bottom
        if not padded[py, px + 1]:
            edges[(x + 1, y + 1)].append((x + 1, y))  # right edge, bottom -> top
    rings = []
    while edges:
        start = next(iter(edges))
        ring = [start]
        cur = start
        prev_dir = None
        while True:
            outs = edges[cur]
            if len(outs) == 1:
                nxt = outs.pop()
            else:
                # Pinch point: keep turning the same way so rings do not cross.
                def turn(o):
                    d = (o[0] - cur[0], o[1] - cur[1])
                    if prev_dir is None:
                        return 0
                    return prev_dir[0] * d[1] - prev_dir[1] * d[0]
                outs.sort(key=turn)
                nxt = outs.pop()
            if not outs:
                del edges[cur]
            prev_dir = (nxt[0] - cur[0], nxt[1] - cur[1])
            cur = nxt
            if cur == start:
                break
            ring.append(cur)
        rings.append(ring)
    return rings


def ring_area(ring):
    a = 0.0
    for i in range(len(ring)):
        x1, y1 = ring[i]
        x2, y2 = ring[(i + 1) % len(ring)]
        a += x1 * y2 - x2 * y1
    return a / 2


def simplify(points, tol):
    """Douglas-Peucker on a closed ring."""
    if len(points) < 8:
        return points
    pts = np.array(points, dtype=np.float64)
    # split at the two farthest apart points so the ring becomes two open chains
    i0 = 0
    i1 = int(np.argmax(((pts - pts[0]) ** 2).sum(axis=1)))
    def dp(chain):
        keep = np.zeros(len(chain), dtype=bool)
        keep[0] = keep[-1] = True
        stack = [(0, len(chain) - 1)]
        while stack:
            a, b = stack.pop()
            if b <= a + 1:
                continue
            p, q = chain[a], chain[b]
            seg = q - p
            n = np.hypot(*seg)
            mid = chain[a + 1:b]
            if n == 0:
                d = np.hypot(*(mid - p).T)
            else:
                d = np.abs(seg[0] * (mid[:, 1] - p[1]) - seg[1] * (mid[:, 0] - p[0])) / n
            k = int(np.argmax(d))
            if d[k] > tol:
                keep[a + 1 + k] = True
                stack.append((a, a + 1 + k))
                stack.append((a + 1 + k, b))
        return chain[keep]
    first = dp(pts[i0:i1 + 1])
    second = dp(np.vstack([pts[i1:], pts[:1]]))
    out = np.vstack([first[:-1], second[:-1]])
    return [tuple(p) for p in out]


def outlines(fine, count):
    scale = ZONE_UNITS / FINE
    result = {}
    for i in range(count):
        mask = fine == i
        if not mask.any():
            continue
        rings = trace_rings(mask)
        rings = [r for r in rings if abs(ring_area(r)) >= 6]
        if not rings:
            continue
        rings.sort(key=lambda r: -abs(ring_area(r)))
        outer = rings[0]
        sign = 1 if ring_area(outer) > 0 else -1
        holes = [r for r in rings[1:] if (ring_area(r) > 0) != (sign > 0)]
        out = []
        for ring in [outer] + holes:
            simple = simplify(ring, 0.85)
            pts = [[int(round(x * scale)), int(round(y * scale))] for x, y in simple]
            if len(pts) >= 3:
                out.append(pts)
        if out:
            result[i] = out
    return result


# ----------------------------------------------------------------------------- naming

def name_regions(zone, seeds, label):
    names = {}
    used = defaultdict(int)
    for i, s in enumerate(seeds):
        if s.get("name"):
            names[i] = s["name"]
    # Exploration areas only give names; they do not decide anything about the shapes.
    areas = sorted(zone["explore"], key=lambda a: -a[2])
    for x, y, aggro, name in areas:
        gx, gy = min(GRID - 1, int(x // CELL)), min(GRID - 1, int(y // CELL))
        i = int(label[gy, gx])
        if i >= 0 and i not in names and not re.search(r"spawn|\bcamp\b$", name, re.I):
            names[i] = name
    for i, s in enumerate(seeds):
        if i in names:
            continue
        # nearest named place
        best = None
        for x, y, aggro, name in zone["explore"] + [(a[0], a[1], 0, a[3]) for a in zone["areas"]]:
            d = math.hypot(x - s["x"], y - s["y"])
            if best is None or d < best[0]:
                best = (d, name)
        base = best[1] if best else zone["name"]
        names[i] = {"wild": f"Outskirts of {base}", "water": f"Waters of {base}"}.get(s["kind"], f"Near {base}")
    final = {}
    for i, n in names.items():
        used[n] += 1
        final[i] = n if used[n] == 1 else f"{n} ({used[n]})"
    return final


# ----------------------------------------------------------------------------- main

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--client", default="C:/games/btnew")
    ap.add_argument("--mysql", default="mysql")
    ap.add_argument("--db", default="blackthorn")
    ap.add_argument("--db-host", default="localhost")
    ap.add_argument("--db-user", default="root")
    ap.add_argument("--db-password", required=True)
    ap.add_argument("--out", default=os.path.join(os.path.dirname(__file__), "..", "..", "GameServer", "blackthorn", "mapfog", "map_regions.json"))
    ap.add_argument("--preview", help="folder for preview PNGs")
    ap.add_argument("--zones", help="comma separated zone ids (default all)")
    args = ap.parse_args()

    zones = load_db(args)
    only = {int(z) for z in args.zones.split(",")} if args.zones else None
    result = {"version": 1, "units": ZONE_UNITS, "zones": {}}
    for zid in sorted(zones):
        if only and zid not in only:
            continue
        zone = zones[zid]
        try:
            height, water, structures = load_zone_client(args.client, zid)
        except FileNotFoundError:
            print(f"zone {zid}: no client data, skipped")
            continue
        logs = []
        seeds, label = build_zone(zone, height, water, structures, logs.append)
        fine = smooth_labels(label, len(seeds))
        shapes = outlines(fine, len(seeds))
        names = name_regions(zone, seeds, label)
        regions = []
        for n, i in enumerate(sorted(shapes, key=lambda i: (seeds[i]["y"], seeds[i]["x"]))):
            s = seeds[i]
            regions.append({
                "id": n + 1,
                "name": names.get(i, zone["name"]),
                "kind": s["kind"],
                "x": int(s["x"]),
                "y": int(s["y"]),
                "rings": shapes[i],
            })
        result["zones"][str(zid)] = {"name": zone["name"], "regions": regions}
        kinds = defaultdict(int)
        for r in regions:
            kinds[r["kind"]] += 1
        print(f"zone {zid:3d} {zone['name']:<24} {len(regions):2d} regions {dict(kinds)} points={sum(len(p) for r in regions for p in r['rings'])}")
        for line in logs:
            print(line)
        if args.preview:
            preview(args.preview, zid, zone, height, water, fine, seeds, regions)

    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        json.dump(result, f, separators=(",", ":"))
    print(f"wrote {args.out} ({os.path.getsize(args.out) // 1024} KB)")


def preview(folder, zid, zone, height, water, fine, seeds, regions):
    from PIL import ImageDraw
    os.makedirs(folder, exist_ok=True)
    h = (height - height.min()) / max(1, height.max() - height.min())
    base = np.stack([h * 200 + 30] * 3, axis=-1)
    base[water] = [40, 70, 140]
    img = Image.fromarray(base.astype(np.uint8)).resize((768, 768), Image.BILINEAR).convert("RGB")
    rng = np.random.default_rng(zid)
    colors = (rng.random((len(seeds), 3)) * 180 + 60).astype(np.uint8)
    over = Image.fromarray(colors[fine]).resize((768, 768), Image.NEAREST)
    img = Image.blend(img, over, 0.35)
    d = ImageDraw.Draw(img)
    k = 768 / ZONE_UNITS
    for r in regions:
        for ring in r["rings"]:
            d.line([(x * k, y * k) for x, y in ring] + [(ring[0][0] * k, ring[0][1] * k)], fill=(0, 0, 0), width=2)
        d.text((r["x"] * k - 20, r["y"] * k), r["name"][:22], fill=(255, 255, 255))
        d.ellipse([r["x"] * k - 3, r["y"] * k - 3, r["x"] * k + 3, r["y"] * k + 3],
                  fill={"town": (255, 220, 0), "camp": (255, 60, 60), "settlement": (255, 140, 0)}.get(r["kind"], (255, 255, 255)))
    img.save(os.path.join(folder, f"zone{zid:03d}.png"))


if __name__ == "__main__":
    main()
