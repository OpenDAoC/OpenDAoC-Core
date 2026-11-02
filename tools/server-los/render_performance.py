import json
from pathlib import Path
import sys

directory=Path(sys.argv[1])
report=json.loads((directory/'comparison.json').read_text())
names={0:'Camelot Hills',1:'Salisbury Plains',19:'Stonehenge Barrows',50:'Avalon City'}
lines=['# Server LoS performance optimization, 2026-11-01','',
       'Measured on the local AMD Ryzen 5 5600X. Final results are in this directory; parent-directory runs are intermediate candidates.', '',
       '| Zone | Before median (µs) | After median (µs) | Speedup | Before P95 (µs) | After P95 (µs) |',
       '|---|---:|---:|---:|---:|---:|']
for r in report['results']:
    lines.append(f"| {names[r['zone']]} | {r['beforeMedianUs']:.1f} | {r['afterMedianUs']:.1f} | {r['speedup']:.2f}× | {r['beforeP95Us']:.1f} | {r['afterP95Us']:.1f} |")
lines += ['',report['method'],'',
          'Each variant executes 2.4 million measured provider checks across three interleaved runs, plus warmups. All400 individual ray answers agree before/after in every run; runtime asset hashes agree; query allocations remain zero. Timings use a fixed historical geometry corpus, not verified playable placements or a production-load simulation. This is not a guarantee that every ray or CPU will be twice as fast.', '',
          'Implementation: surface-area BVH partitions, four-child SIMD double-precision bounds tests with a scalar fallback, compact precomputed triangle edges, far-mesh rejection, and direct traversal of validated regular terrain cells. Terrain tests use the original exported triangles. Nonconforming terrain groups use the general BVH. No visibility caching or collision-policy changes.', '',
          'Correctness:81 focused tests passed, including5,000 hierarchy-vs-exhaustive rays and10,000 terrain-vs-general forward/reverse comparisons.53 relevant tests also passed with hardware intrinsics disabled. Both the build and live92-zone startup are checked separately.', '',
          'Reproduce with tools/server-los/benchmark/LosBenchmark.dll <runtime-lib> <collision-directory> <parity-directory> <new-result.json>, retaining the original provider assembly for before runs. tools/server-los/compare_performance.py checks matched inputs/results, zero allocations and the2× minimum zone-median threshold.']
(directory/'README.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')
