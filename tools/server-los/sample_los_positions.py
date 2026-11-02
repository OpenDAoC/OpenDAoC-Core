"""Reproducible surface-based LoS test pairs; never claims client agreement.

Requires Python 3.12+ and NumPy. Inputs are completed server collision OBJ files.
Run from the checkout with --mesh-directory Debug/collision --output <new.csv>.
"""
from __future__ import annotations

import argparse
import csv
import hashlib
import json
import math
from pathlib import Path

import numpy as np


class Mesh:
    def __init__(self, path: Path):
        vertices, faces, terrain_faces = [], [], []
        group = ""
        with path.open(encoding="utf-8-sig") as stream:
            for raw in stream:
                parts = raw.partition("#")[0].split()
                if not parts:
                    continue
                if parts[0] == "g":
                    group = " ".join(parts[1:])
                if parts[0] == "v":
                    vertices.append([float(value) * 32.0 for value in parts[1:4]])
                elif parts[0] == "f":
                    indices = [int(value.partition("/")[0]) for value in parts[1:]]
                    indices = [value - 1 if value > 0 else len(vertices) + value for value in indices]
                    for i in range(2, len(indices)):
                        if group == "terrain":
                            terrain_faces.append(len(faces))
                        faces.append([indices[0], indices[i - 1], indices[i]])
        self.triangles = np.asarray(vertices, dtype=np.float64)[np.asarray(faces)]
        if not len(self.triangles) or not np.isfinite(self.triangles).all():
            raise ValueError(f"Empty or nonfinite mesh: {path}")
        self.edge1 = self.triangles[:, 1] - self.triangles[:, 0]
        self.edge2 = self.triangles[:, 2] - self.triangles[:, 0]
        normal = np.cross(self.edge1, self.edge2)
        areas2 = np.linalg.norm(normal, axis=1)
        # Coordinates are OBJ (world X, height, world Y), scaled back to world units.
        # Exported terrain has +Y normals. Indoor normals were inspected separately.
        self.surfaces = np.flatnonzero((normal[:, 1] >= areas2 * 0.85) & (areas2 > 1.0))
        self.weights = areas2[self.surfaces]
        self.weights /= self.weights.sum()
        self.minimum = self.triangles.min(axis=1)
        self.maximum = self.triangles.max(axis=1)
        self.centers = self.triangles.mean(axis=1)
        self.terrain_cells = {}
        for face in terrain_faces:
            center = self.centers[face]
            key = (math.floor(center[0] / 256), math.floor(center[2] / 256))
            self.terrain_cells.setdefault(key, []).append(face)
        self.nodes = []
        self._build(np.arange(len(self.triangles)))

    def _build(self, indices):
        minimum = self.minimum[indices].min(axis=0)
        maximum = self.maximum[indices].max(axis=0)
        node = len(self.nodes)
        self.nodes.append(None)
        if len(indices) <= 12:
            self.nodes[node] = (minimum, maximum, -1, -1, indices)
        else:
            axis = np.argmax(np.ptp(self.centers[indices], axis=0))
            order = indices[np.argsort(self.centers[indices, axis], kind="stable")]
            middle = len(order) // 2
            left = self._build(order[:middle])
            right = self._build(order[middle:])
            self.nodes[node] = (minimum, maximum, left, right, None)
        return node

    def blocked(self, start, end):
        direction = end - start
        nonzero = direction != 0
        stack = [0]
        while stack:
            minimum, maximum, left, right, indices = self.nodes[stack.pop()]
            if np.any((start[~nonzero] < minimum[~nonzero]) | (start[~nonzero] > maximum[~nonzero])):
                continue
            a = (minimum[nonzero] - start[nonzero]) / direction[nonzero]
            b = (maximum[nonzero] - start[nonzero]) / direction[nonzero]
            near = max(0.0, np.minimum(a, b).max(initial=0.0))
            far = min(1.0, np.maximum(a, b).min(initial=1.0))
            if near > far:
                continue
            if indices is None:
                stack.extend((left, right))
                continue
            e1, e2 = self.edge1[indices], self.edge2[indices]
            p = np.cross(direction, e2)
            determinant = np.einsum("ij,ij->i", e1, p)
            valid = determinant != 0
            if not valid.any():
                continue
            indices, e1, e2, p, determinant = indices[valid], e1[valid], e2[valid], p[valid], determinant[valid]
            offset = start - self.triangles[indices, 0]
            u = np.einsum("ij,ij->i", offset, p) / determinant
            q = np.cross(offset, e1)
            v = np.einsum("j,ij->i", direction, q) / determinant
            t = np.einsum("ij,ij->i", e2, q) / determinant
            if np.any((u >= 0) & (v >= 0) & (u + v <= 1) & (t > 1e-8) & (t < 1 - 1e-8)):
                return True
        return False

    def terrain_height(self, point):
        """Outdoor terrain floor at XY, independent of fixture/helper surfaces."""
        key = (math.floor(point[0] / 256), math.floor(point[2] / 256))
        for face in self.terrain_cells.get(key, ()):
            a = self.triangles[face, 0]
            e, f = self.edge1[face], self.edge2[face]
            x, y = point[0] - a[0], point[2] - a[2]
            determinant = e[0] * f[2] - e[2] * f[0]
            if determinant == 0:
                continue
            u = (x * f[2] - y * f[0]) / determinant
            v = (e[0] * y - e[2] * x) / determinant
            if u >= -1e-9 and v >= -1e-9 and u + v <= 1 + 1e-9:
                return a[1] + u * e[1] + v * f[1]
        return None

    def surface_pool(self, rng, size, topmost=False, minimum_height=None):
        pool, seen = [], set()
        # Sample by surface area, not triangle count; mesh tessellation doesn't bias positions.
        for _ in range(size * 12):
            face = rng.choice(self.surfaces, p=self.weights)
            u, v = rng.random(2)
            if u + v > 1:
                u, v = 1 - u, 1 - v
            # Keep off triangle edges to reduce rounding/teleport edge ambiguity.
            u, v = 0.1 + 0.7 * u, 0.1 + 0.7 * v
            point = self.triangles[face, 0] + u * self.edge1[face] + v * self.edge2[face]
            # Packet positions are integer feet coordinates, with two-unit floor clearance.
            point = np.array([round(point[0]), math.ceil(point[1]) + 2, round(point[2])], dtype=np.float64)
            terrain = self.terrain_height(point)
            if terrain is not None and point[1] < terrain:
                continue
            if minimum_height is not None and point[1] < minimum_height:
                continue
            key = tuple(point)
            if key in seen:
                continue
            if self.blocked(point, point + [0, 96, 0]):
                continue
            if topmost and self.blocked(point, np.array([point[0], self.maximum[:, 1].max() + 128, point[2]])):
                continue
            eye = point + [0, 64, 0]
            if any(self.blocked(eye, eye + offset) for offset in ([16, 0, 0], [-16, 0, 0], [0, 0, 16], [0, 0, -16])):
                continue
            seen.add(key)
            pool.append(point)
            if len(pool) >= size:
                break
        if len(pool) < 150:
            raise ValueError(f"Only {len(pool)} usable surface candidates")
        return np.asarray(pool)


def sample(mesh, rng, count, topmost=False, minimum_height=None):
    pool = mesh.surface_pool(rng, 1800, topmost, minimum_height)
    desired = {False: count - count // 2, True: count // 2}
    selected = {False: [], True: []}
    overflow = []
    used = set()
    for source_index in rng.permutation(len(pool)):
        source = pool[source_index]
        deltas = pool - source
        distance = np.linalg.norm(deltas, axis=1)
        # Three-dimensional distance <=1700 leaves margin below the requested1800.
        candidates = np.flatnonzero((distance >= 200) & (distance <= 1700) & (np.abs(deltas[:, 1]) <= 400))
        if not len(candidates):
            continue
        first = None
        for target_index in rng.permutation(candidates)[:20]:
            target = pool[target_index]
            blocked = mesh.blocked(source + [0, 64, 0], target + [0, 64, 0])
            first = first or (source_index, target_index, blocked)
            if len(selected[blocked]) >= desired[blocked]:
                continue
            selected[blocked].append((source_index, target_index, blocked))
            used.add(source_index)
            break
        else:
            if first:
                overflow.append(first)
        if all(len(selected[k]) == desired[k] for k in desired):
            break
    rows = selected[False] + selected[True]
    for pair in overflow:
        if len(rows) == count:
            break
        if pair[0] not in used:
            rows.append(pair)
            used.add(pair[0])
    if len(rows) != count:
        raise ValueError(f"Could only form {len(rows)}/{count} distinct source pairs")
    rng.shuffle(rows)
    return [(pool[a], pool[b], blocked) for a, b, blocked in rows], len(pool)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mesh-directory", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--seed", type=int, default=20261101)
    parser.add_argument("--count", type=int, default=100)
    parser.add_argument("--zones", default="0:239,1:239,19:20,50:50")
    parser.add_argument("--topmost", action="store_true", help="Reject surfaces with any static geometry overhead; can select roofs.")
    parser.add_argument("--minimum-height", type=float, help="Restrict sampled feet to this world Z or higher; selection filter, not a geometry change.")
    parser.add_argument("--allow-unverified-surfaces", action="store_true", help="Explicitly generate geometry-only samples, which may be roofs/out of bounds. These are not validated gameplay spots.")
    args = parser.parse_args()
    if not args.allow_unverified_surfaces:
        parser.error("This sampler does not validate playable bounds or reachability. Use verified gameplay positions, or explicitly opt into geometry-only diagnostics with --allow-unverified-surfaces.")
    if args.count < 1 or args.count > 100:
        parser.error("count must be1..100")
    if args.output.exists() or args.output.with_suffix(".metadata.json").exists():
        parser.error("choose a new output path")
    records, metadata = [], {"seed": args.seed, "numpy": np.__version__, "placement_validation": "unverified_geometry_surfaces_not_gameplay_locations", "zones": []}
    for spec in args.zones.split(","):
        zone, region = (int(x) for x in spec.split(":"))
        path = args.mesh_directory / f"zone{zone:03}.obj"
        rng = np.random.default_rng(np.random.SeedSequence([args.seed, zone]))
        mesh = Mesh(path)
        pairs, pool_size = sample(mesh, rng, args.count, args.topmost, args.minimum_height)
        hints = []
        for index, (source, target, blocked) in enumerate(pairs, 1):
            # OBJ components X,height,Y -> game world X,Y,Z.
            records.append([zone, region, index, int(source[0]), int(source[2]), int(source[1]), int(target[0]), int(target[2]), int(target[1])])
            hints.append({"index": index, "exported_static_ray_blocked": bool(blocked)})
        metadata["zones"].append({"zone": zone, "region": region, "mesh_sha256": hashlib.sha256(path.read_bytes()).hexdigest(), "surface_triangles": len(mesh.surfaces), "candidate_pool": pool_size, "count": len(pairs), "clear": sum(not p[2] for p in pairs), "blocked": sum(p[2] for p in pairs), "hints": hints})
        print(f"zone{zone:03}: {len(pairs)} pairs; static clear={sum(not p[2] for p in pairs)} blocked={sum(p[2] for p in pairs)}", flush=True)
    metadata["selection"] = "Area-weighted upward OBJ +Y triangle surfaces, normal.y/length>=0.85; integer feet ceil(surface height)+2; 96-unit head clearance; 16-unit lateral eye clearance; pair 3D distance200..1700; abs elevation difference<=400; eyes64. Aim50/50 static hints without falsifying shortage. Distinct source positions."
    metadata["topmost_filter"] = args.topmost
    metadata["minimum_height_filter"] = args.minimum_height
    metadata["limitations"] = ["Not client results or a parity measurement.", "Static hints omit dynamic door state and may differ from the server with closed doors.", "Upward triangles can include roofs/platforms; samples are not a navmesh reachability proof. The harness must report placement failures instead of silently replacing samples.", "Client model-specific eye offsets may differ from64 and must be normalized or reported.", "Normals, terrain, fixtures and coverage follow the declared exported server policy; no inferred underground positions."]
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("w", newline="", encoding="utf-8") as stream:
        writer = csv.writer(stream)
        writer.writerow(["zone", "region", "index", "source_x", "source_y", "source_z", "target_x", "target_y", "target_z"])
        writer.writerows(records)
    args.output.with_suffix(".metadata.json").write_text(json.dumps(metadata, indent=2), encoding="utf-8")
    print(args.output.resolve())


if __name__ == "__main__":
    main()
