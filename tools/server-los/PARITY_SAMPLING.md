# Reproducible client/server LoS sampling

**Geometry-only diagnostic sampler, not a gameplay-placement validator.** Barrows
sample47 selected a roof/out-of-bounds surface despite passing its head-clearance
checks. Generation now requires explicit `--allow-unverified-surfaces`; the output
metadata marks every generated location unverified. Gameplay parity testing needs
separately verified reachable positions. Do not count successful replies as proof
of valid placement. A complete replacement reachability validator is not yet implemented.

```powershell
python tools/server-los/sample_los_positions.py --mesh-directory Debug/collision --output tools/server-los/artifacts/parity-samples-20261101.csv --seed 20261101 --allow-unverified-surfaces
```

Requires Python and NumPy. The accompanying metadata records the NumPy version,
seed, each input mesh's SHA256, sample counts and static ray hints. Each zone has
its own random stream derived from the common seed and zone ID, so selecting one
zone independently preserves that zone's samples. Use a new output path; existing
samples are never overwritten.

CSV columns are exactly:

`zone,region,index,source_x,source_y,source_z,target_x,target_y,target_z`

Coordinates are integer **world feet positions**, not zone-local or eye positions.
The default mapping is zones 0/1 to region 239, zone 19 to region 20 and zone 50 to
region 50. `index` is 1 through 100 per zone. The harness adds 64 to both NPC eyes.

## Selection

1. Read actual exported collision triangles and scale OBJ coordinates back to
   world units. Retain upward OBJ +Y normals with vertical component at least
   85% of normal magnitude (slope approximately 32 degrees or less).
2. Draw an area-weighted surface pool using seed 20261101. Positions are sampled
   inside triangles, away from edges, then rounded to packet coordinates; feet
   height is the ceiling of the surface height plus 2 world units.
3. Require 96 units of unobstructed space above the feet and 16 units of lateral
   clearance in four directions at eye height 64.
4. Choose target surfaces 200–1700 units away in 3D, with elevation difference at
   most 400. Both endpoints satisfy the same surface/clearance rules.
5. Seek 50 static-clear and 50 static-blocked rays with distinct source positions.
   If that split is unavailable, preserve valid pairs and report the actual split.

This is randomized, stratified test coverage; the visibility quota means it is
not an unbiased estimate of all gameplay LoS checks. The static hints are computed
offline and are **not client results**. They omit runtime door states.

## Runtime safeguards and limits

- Upward surfaces can include roofs/platforms. Sampling is not proof that a player
  can walk there from a portal. Client placement failures must be recorded, not
  silently replaced with another sample.
- Water and dynamic world state are not inferred by this sampler.
- The client derives eye offsets from model-table height and scale. A model's
  nominal size 100 alone does not prove its eye offset is 64. Normalize the client
  proxies to the server test endpoints or report this as a comparison difference.
- Only observations collected by the runtime harness establish agreement. Do not
  label the offline hints or a successful CSV generation as client parity.

Outdoor candidates now also require feet at or above the terrain field at their XY, regardless of head-clearance distance. This excludes fixture/helper surfaces buried beneath terrain (observed original zone0 sample76). Existing generated CSV artifacts are preserved; regenerations with this revision may differ despite the same random seed. This floor filter does not model water or prove interior accessibility.
