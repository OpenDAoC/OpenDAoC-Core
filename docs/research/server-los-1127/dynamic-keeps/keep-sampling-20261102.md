# Keep sampling, 2026-11-02

`tools/server-los/sample_keep_los_positions.py` generated 2,100 pairs: 100 distinct source positions for each of the 21 supported keeps in the live runtime inventory. The other 18 inventory entries are explicitly unsupported and have no invented coordinates or results. Seed20261102 and model920's native eye offset60 are recorded with inventory, catalog and mesh hashes.

Sample candidates mix terrain exterior, open keep surfaces and covered keep surfaces. They require upward support, an eight-unit supported footprint, 96units of overhead clearance, and 16units of lateral eye clearance. Below-terrain candidates are rejected. Each keep has a terrain-supported observer with open sky, within2500XY and1500vertical units of both endpoints. Pairs are200..1700units apart. Final independent validation found no zone-bound, distance, duplicate-source or water-floor-lift violations. Offline geometry predictions are balanced1,050clear/1,050blocked.

These are geometric placement checks, not certification of normal gameplay reachability. Covered/open keep surfaces can include inaccessible areas. The snapshot includes its actual intact/climbing/closed-door states; it does not test every damaged or open-door combination. The predictions are not client/server comparison results. The parent task owns the live tour and its outcome report.

Artifacts:

- `C:/Temp/keep-parity-samples.csv`: complete grouped CSV, SHA2560271d3fdda3053bce3dc5e05d5902c918bebfe5423cc8671331be930ca2da854.
- `C:/Temp/keep-parity-samples.json`: per-pair surface categories, offline predictions, input hashes and unsupported entries.
- `C:/Temp/keep-parity-samples-keepNNN.csv`: individual keep batches, including keep050 for Benowyc.
- `keep-sampling-20261102-summary.json`: compact tracked validation and inventory coverage.

The sampler exits2 when any inventory keep is unsupported, even when all supported keeps successfully yield100pairs. Check metadata status instead of treating unsupported inventory entries as successful coverage.
