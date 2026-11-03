"""Real-asset regression: gate render geometry removed, dedicated collision retained."""
import hashlib
import json
from pathlib import Path
import numpy as np
from sample_los_positions import Mesh

root = Path(__file__).resolve().parents[2]
before = root / 'tools/server-los/artifacts/gate-before-install/zone000.obj'
after = root / 'Debug/collision/zone000.obj'

def fixture_triangles(path):
    vertices, triangles = [], []
    group = ''
    for line in path.read_text().splitlines():
        f = line.split()
        if not f: continue
        if f[0] == 'v': vertices.append(tuple(float(v)*32 for v in f[1:4]))
        elif f[0] == 'g': group = ' '.join(f[1:])
        elif f[0] == 'f' and group == 'fixture-1562':
            assert len(f) == 4
            triangles.append(tuple(vertices[int(i)-1] for i in f[1:]))
    return triangles

old, new = fixture_triangles(before), fixture_triangles(after)
# Independently mapped NIF shape order: first shape is the 1586-triangle collidee.
assert len(new) == 1586 and old[:1586] == new
mesh = Mesh(after)
start = np.array([556258., 2611., 524612.])
end = np.array([554899., 3017.65625, 525426.])
assert not mesh.blocked(start, end)
# Probe through the retained collidee triangle which the old below-terrain ray hit.
triangle = np.array(new[231208-229808])
normal = np.cross(triangle[1]-triangle[0],triangle[2]-triangle[0])
normal /= np.linalg.norm(normal)
center = triangle.mean(axis=0)
assert mesh.blocked(center-normal*32, center+normal*32)
result = dict(before_sha256=hashlib.sha256(before.read_bytes()).hexdigest(),
    after_sha256=hashlib.sha256(after.read_bytes()).hexdigest(),
    gate_before_triangles=len(old), gate_after_triangles=len(new),
    dedicated_collidee_unchanged=True, corrected_gate_ray_clear=True,
    retained_collidee_control_ray_blocked=True,
    kind='Independent actual exported-asset regression; not a client reply')
report=root/'docs/research/server-los-1127/parity-20261101/gate-export-regression.json'
report.write_text(json.dumps(result,indent=2)+'\n')
print(json.dumps(result))
