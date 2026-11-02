"""Reproduce water58 ray hits without changing runtime endpoints or geometry."""
import hashlib
import json
from pathlib import Path
import numpy as np
from sample_los_positions import Mesh

root = Path(__file__).resolve().parents[2]
path = root / 'Debug/collision/zone000.obj'
mesh = Mesh(path)
target = np.array([573467., 2630., 501071.])
cases = []
for feet in (2300., 2339.):
    start = np.array([573243., feet + 60., 499809.])
    direction = target - start
    cross = np.cross(direction, mesh.edge2)
    det = np.einsum('ij,ij->i', mesh.edge1, cross)
    ids = np.flatnonzero(np.abs(det) > 1e-10)
    offset = start - mesh.triangles[ids, 0]
    u = np.einsum('ij,ij->i', offset, cross[ids]) / det[ids]
    q = np.cross(offset, mesh.edge1[ids])
    v = np.einsum('j,ij->i', direction, q) / det[ids]
    t = np.einsum('ij,ij->i', mesh.edge2[ids], q) / det[ids]
    hits = []
    for idx in np.flatnonzero((u >= 0) & (v >= 0) & (u + v <= 1) & (t > 0) & (t < 1)):
        point = start + direction * t[idx]
        hits.append(dict(triangle=int(ids[idx]), fraction=float(t[idx]), world_xyz=point[[0, 2, 1]].tolist()))
    cases.append(dict(source_feet_z=feet, source_eye_z=feet+60, target_eye_z=2630,
                      static_clear=not mesh.blocked(start, target), hits=sorted(hits,key=lambda h:h['fraction'])))
result = dict(mesh_sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
              kind='Independent NumPy triangle analysis, not a fresh client reply',
              terrain_at_source=mesh.terrain_height(np.array([573243.,0.,499809.])), cases=cases)
sector = root / 'tools/server-los/artifacts/zone000-final/extracted/E47AA49602F72427A54D0D378C86F66CD99612FF2163D1ADFB0BCFF29203D187/SECTOR.DAT'
section = sector.read_text().split('[river01]',1)[1].split('[',1)[0].strip()
fields = dict(line.split('=',1) for line in section.splitlines() if '=' in line)
polygon = []
for bank in ('left00','left01','right01','right00'):
    polygon.append([int(v)*256 for v in fields[bank].split(',')[:2]])
x,y = 573243-548864,499809-483328
inside = False
previous = polygon[-1]
for current in polygon:
    x1,y1 = previous; x2,y2 = current
    if (y1>y)!=(y2>y) and x < (x2-x1)*(y-y1)/(y2-y1)+x1: inside = not inside
    previous = current
result['water_asset'] = dict(section='river01',name=fields['name'],height=int(fields['height']),
    source_local_xy=[x,y],bank_polygon_local_xy=polygon,source_inside_polygon=inside,
    sector_sha256=hashlib.sha256(sector.read_bytes()).hexdigest(),raw_section=section)
output = root / 'docs/research/server-los-1127/parity-20261101/water58-ray-analysis.json'
output.write_text(json.dumps(result, indent=2)+'\n')
print(json.dumps(result))
