"""Assemble only complete exports; preserve existing validated zones and height table."""
import hashlib
import json
from pathlib import Path
import shutil
import sys

baseline, destination = map(lambda p: Path(p).resolve(), sys.argv[1:3])
destination.mkdir(parents=True, exist_ok=False)
for path in baseline.iterdir():
    if path.suffix in ('.json', '.obj'):
        shutil.copy2(path, destination / path.name)
results = {}
for batch in map(Path,sys.argv[3:]):
    for result in json.loads((batch/'results.json').read_text()):
        result['export_directory'] = str(batch / f"zone{result['zone']:03}")
        results[result['zone']] = result
for result in results.values():
    if not result['complete']:
        continue
    source = Path(result['export_directory'])
    manifest = source / f"zone{result['zone']:03}.json"
    data = json.loads(manifest.read_text())
    if not data['Complete']:
        raise ValueError(f'Incomplete manifest {manifest}')
    files = [manifest.name, data['StaticMesh']]
    if data.get('Grounding'): files.append(data['Grounding'])
    for door in data['Doors']:
        files.append(door['ClosedMesh'])
        if door.get('OpenMesh'): files.append(door['OpenMesh'])
    for name in files:
        if Path(name).name != name: raise ValueError('Unsafe manifest filename')
        shutil.copy2(source/name,destination/name)
hashes={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in destination.iterdir()}
report=dict(attempted=len(results),complete=sum(r['complete'] for r in results.values()),runtimeDirectory=str(destination),runtimeZoneCount=len(list(destination.glob('zone*.json'))),results=sorted(results.values(),key=lambda r:r['zone']),hashes=hashes,limitations='Complete means exporter and server mesh validation passed, not client parity. Runtime keep components still fail closed; housing and proxy exports remain unsupported.')
(destination.parent/'coverage.json').write_text(json.dumps(report,indent=2))
print(json.dumps({k:v for k,v in report.items() if k not in ('results','hashes')}))
