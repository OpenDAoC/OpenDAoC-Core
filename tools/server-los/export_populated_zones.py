"""Batch the canonical exporter for a DB-verified zone inventory; retain failures."""
import concurrent.futures
import json
from pathlib import Path
import subprocess
import sys
import time

root = Path(__file__).resolve().parents[2]
inventory = Path(sys.argv[1]).resolve()
output = Path(sys.argv[2]).resolve()
output.mkdir(parents=True, exist_ok=False)
zones = json.loads(inventory.read_text(encoding='utf-8-sig'))
(output / 'inventory.json').write_text(json.dumps(zones, indent=2))
exporter = root / 'tools/server-los/bin/Release/net10.0/Blackthorn.ServerLos.Export.dll'
tiny = r'D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll'

def run(zone):
    ident = zone['ZoneID']
    target = output / f'zone{ident:03}'
    start = time.monotonic()
    with (output / f'zone{ident:03}.log').open('w') as log:
        proc = subprocess.run(['dotnet', str(exporter), r'C:\games\btnew', str(ident), str(target), tiny], stdout=log, stderr=subprocess.STDOUT)
    diagnostics = target / 'export-diagnostics.json'
    result = dict(zone=ident, name=zone['Name'], mobs=zone['MobCount'], exit_code=proc.returncode, seconds=round(time.monotonic()-start,1))
    if diagnostics.exists():
        diag = json.loads(diagnostics.read_text())
        result.update(complete=diag['complete'], triangles=diag['staticTriangles'], errors=diag['errors'])
    else:
        result.update(complete=False, errors=['No diagnostics; inspect export log'])
    return result

results = []
with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
    for future in concurrent.futures.as_completed([pool.submit(run,z) for z in zones]):
        result = future.result()
        results.append(result)
        (output / 'results.json').write_text(json.dumps(sorted(results,key=lambda r:r['zone']),indent=2))
        print(json.dumps(dict(done=len(results), total=len(zones), **result)),flush=True)
