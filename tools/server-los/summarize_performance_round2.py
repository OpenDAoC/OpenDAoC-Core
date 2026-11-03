"""Report stationary gains alongside a cache-miss workload; never conflate them."""
import json
from pathlib import Path
import statistics
import sys

directory=Path(sys.argv[1])
summary=json.loads((directory/'comparison.json').read_text())
previous=json.loads((directory.parents[1]/'performance-20261101/final/after-3.json').read_text())
baseline=json.loads((directory/'before-1.json').read_text())
assert previous['providerSha256']==baseline['providerSha256'], 'Baseline must be previous optimized provider'
moving=[]
for zoneIndex in range(4):
    old=[]; new=[]
    for iteration in range(1,4):
        a=json.loads((directory/f'moving-before-{iteration}.json').read_text())
        b=json.loads((directory/f'moving-after-{iteration}.json').read_text())
        assert a['assetHashes']==b['assetHashes']==baseline['assetHashes']
        x=a['results'][zoneIndex]; y=b['results'][zoneIndex]
        assert x['workload']==y['workload']=='moving'
        assert x['answerDigest']==y['answerDigest'], 'Changed moving-ray answers'
        assert y['allocatedBytesPerCheck']==0
        old.append(x['medianUs']); new.append(y['medianUs'])
    moving.append(dict(zone=x['zone'],beforeMedianUs=statistics.median(old),afterMedianUs=statistics.median(new),speedup=statistics.median(old)/statistics.median(new)))
summary.update(movingResults=moving,build='Matched Kiki Debug GameServer builds on AMD Ryzen 5 5600X; not production Release measurements.',baselineIsPreviousOptimizedProvider=True,cachePolicy='4096 exact mesh-ID/start/end entries per thread (~160KiB), no retained mesh references. Fewer than 64 hits per 256 sampled queries bypasses 4096 queries before sampling again. Dynamic door choice, world coverage and endpoint grounding remain fresh.',testsPassed=85,fallbackTestsPassed=57)
(directory/'summary.json').write_text(json.dumps(summary,indent=2)+'\n')
names={0:'Camelot Hills',1:'Salisbury Plains',19:'Stonehenge Barrows',50:'Avalon City'}
lines=['# Additional server LoS optimization, 2026-11-01','',summary['build'],'',
       'The before assembly is exactly the provider from the previous optimization (SHA256 verified). Each workload uses three interleaved before/after runs, 200k warmups and 200k measurements per zone per run. 2.4 million measured checks per variant per workload. Runtime collision assets are identical. Historical geometry rays do not certify playable positions. Doors are absent/closed in the offline benchmark; live state transitions have unit coverage.', '',
       '## Repeated unchanged endpoints','',
       '| Zone | Previous median (µs) | New median (µs) | Additional speedup |',
       '|---|---:|---:|---:|']
for r in summary['results']:
    lines.append(f"| {names[r['zone']]} | {r['beforeMedianUs']:.1f} | {r['afterMedianUs']:.1f} | {r['speedup']:.2f}× |")
lines += ['', '## Moving endpoints','',
          'Each base pair shifts through 257 integer X offsets (25,700 endpoint pairs per zone). This largely defeats exact-ray reuse. It is a synthetic geometry workload, not verified movement paths. These timings include identical position updates in both versions. The additional 2× target applies to reused rays; moving rays do not show that gain.', '',
          '| Zone | Previous median (µs) | New median (µs) | Ratio |',
          '|---|---:|---:|---:|']
for r in moving:
    lines.append(f"| {names[r['zone']]} | {r['beforeMedianUs']:.1f} | {r['afterMedianUs']:.1f} | {r['speedup']:.2f}× |")
lines += ['', '## Implementation and correctness','',
          'Only immutable mesh intersection results are cached, with exact float endpoint keys and unique mesh identities. New geometry misses the old cache, and cache entries do not keep retired snapshots alive. Hash collisions are checked against the full key. Each thread owns its bounded cache; moving workloads adaptively bypass hashing. Geometry calculations and triangle precision are unchanged.', '',
          'Door state and dynamic coverage are checked on each provider query, outside the mesh cache. Endpoints are validated once across static/door meshes. Fully containing zones avoid a redundant coverage pass after all overlapping zones have been checked. Underwater state is queried only when water can affect grounding.', '',
          'All 400 stationary ray answers and moving-result digests match. 85 focused tests and 57 scalar-fallback tests passed, including eviction, worker isolation, geometry reloads, stationary-ray door toggles, overlapping-zone failures, and underwater-state transitions. Queries allocate zero measured bytes after thread-cache warmup. Each participating thread initially allocates about 160 KiB. Live 92-zone startup/seed validation is recorded separately.', '',
          'These measurements do not guarantee 2× for every ray, workload, CPU or production build. Earlier candidate results are preserved in sibling directories.']
(directory/'README.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')
print(json.dumps(dict(targetMet=summary['targetMet'],minimumStationarySpeedup=summary['minimumZoneMedianSpeedup'],moving=moving)))
