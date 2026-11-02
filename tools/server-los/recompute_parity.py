"""Offline recomputation; recorded client/server answers are retained, never replaced.

Requires NumPy and sample_los_positions.py. Doors are reported separately under an
explicit all-closed assumption, because historical runtime door states are absent.
"""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import numpy as np
from sample_los_positions import Mesh

p = argparse.ArgumentParser(description=__doc__)
p.add_argument("--mesh-directory", type=Path, required=True)
p.add_argument("--input", type=Path, action="append", required=True)
p.add_argument("--output", type=Path, required=True)
p.add_argument("--native-overrides", type=Path)
a = p.parse_args()
overrides = json.loads(a.native_overrides.read_text()) if a.native_overrides else []
meshes, doors, hashes = {}, {}, {}
rows, summaries = [], {}
for source_file in a.input:
    hashes[str(source_file)] = hashlib.sha256(source_file.read_bytes()).hexdigest()
    for row in csv.DictReader(source_file.open()):
        if row["status"] != "Completed":
            raise ValueError("Input contains an inconclusive observation")
        zone = int(row["zone"])
        if zone not in meshes:
            manifest_path = a.mesh_directory / f"zone{zone:03}.json"
            manifest = json.loads(manifest_path.read_text())
            if manifest.get("Complete") is not True:
                raise ValueError("Incomplete mesh asset")
            path = a.mesh_directory / manifest["StaticMesh"]
            meshes[zone] = Mesh(path)
            hashes[str(path)] = hashlib.sha256(path.read_bytes()).hexdigest()
            doors[zone] = []
            for door in manifest.get("Doors", []):
                path = a.mesh_directory / door["ClosedMesh"]
                doors[zone].append(Mesh(path))
                hashes[str(path)] = hashlib.sha256(path.read_bytes()).hexdigest()
        coords = [float(row[k]) for k in ("source_x", "source_y", "source_z", "target_x", "target_y", "target_z")]
        effective = coords[:]
        evidence = "requested server feet; native visual position not individually measured"
        for override in overrides:
            if override["zone"] == zone and override["requested"] == coords:
                effective = override["effective"]
                evidence = override["evidence"]
        sx, sy, sz, tx, ty, tz = effective
        start, end = np.array([sx, sz + 60, sy]), np.array([tx, tz + 60, ty])
        static = not meshes[zone].blocked(start, end)
        closed = static and not any(mesh.blocked(start, end) for mesh in doors[zone])
        client = row["client_los"].lower() == "true"
        item = dict(row)
        item.update(input_file=source_file.name, endpoint_evidence=evidence,
                    effective_source_z=sz, effective_target_z=tz,
                    offline_eye60_static_los=static, offline_eye60_all_doors_closed_los=closed,
                    offline_static_matches_recorded_client=static == client)
        rows.append(item)
        counts = summaries.setdefault(str(zone), {"count": 0, "recorded_matches": 0, "offline_static_matches": 0, "closed_door_changes": 0})
        counts["count"] += 1
        counts["recorded_matches"] += row["server_los"].lower() == row["client_los"].lower()
        counts["offline_static_matches"] += static == client
        counts["closed_door_changes"] += static != closed
if not rows:
    raise ValueError("No observations")
a.output.parent.mkdir(parents=True, exist_ok=True)
with a.output.open("x", newline="") as stream:
    writer = csv.DictWriter(stream, fieldnames=list(rows[0]))
    writer.writeheader()
    writer.writerows(rows)
metadata = {"kind": "offline recomputation, NOT fresh client queries", "eye_offset": 60,
            "collision": "two-sided static triangles; closed-door result is a separate assumption",
            "limitations": "NumPy offline implementation, not the running C# provider; no runtime door snapshots; recorded answers unchanged; known measured endpoint adjustments explicitly listed",
            "summaries": summaries, "sha256": hashes}
a.output.with_suffix(".metadata.json").write_text(json.dumps(metadata, indent=2) + "\n")
print(json.dumps(summaries))
