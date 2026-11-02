"""Render the retained export report without implying gameplay/client validation."""
import json
from pathlib import Path
import sys

directory=Path(sys.argv[1])
report=json.loads((directory/'coverage.json').read_text())
lines=['# Populated-zone LoS assets, 2026-11-01','',
       'Source: read-only production Mob placements joined to database Zones by region and half-open XY bounds (zone coordinates multiplied by8192). All mobs/NPCs included; no level, realm, or hostility filter.', '',
       f"Attempted {report['attempted']} populated zones; generated {report['complete']} complete exports. Runtime directory contains {report['runtimeZoneCount']} zones including previously installed Avalon City, which has no production Mob rows.",'',
       'Complete exports passed the actual mesh and grounding loaders. The combined directory passed the actual server provider load (see load-validation.json). Existing collision meshes and grounding grids remain byte-identical. Barrows manifest differs only by an explicit null Grounding field.', '',
       'This is asset generation and loader validation, not client parity or navigable-position validation. Runtime keep components still make affected zones fail closed. Housing, proxies, absent client zones, missing model payloads and unsupported tree payloads remain incomplete; no incomplete candidate was installed.', '',
       'Artifacts: Debug/collision in Kiki server-los-3d. Original exports and individual diagnostics: C:/Users/joshl/AppData/Local/Temp/blackthorn-los-populated-20261101 and blackthorn-los-populated-retry-20261101. Previous runtime assets are backed up at C:/Users/joshl/AppData/Local/Temp/blackthorn-los-before-populated-20261101. coverage.json pins runtime hashes and export provenance.', '',
       '| Zone | Name | Mobs | Static export | First failure |',
       '|---:|---|---:|---|---|']
for result in report['results']:
    error='' if result['complete'] else result['errors'][0].replace('\r',' ').replace('\n',' ').replace('|','/')
    lines.append(f"| {result['zone']} | {result['name']} | {result['mobs']} | {'Complete' if result['complete'] else 'Unsupported'} | {error} |")
(directory/'README.md').write_text('\n'.join(lines)+'\n')
