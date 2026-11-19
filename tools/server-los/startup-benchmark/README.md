# Startup collision benchmark

Build this small .NET 10 harness, then run it in a fresh process against a built
server runtime and the collision asset directory:

```powershell
dotnet build tools/server-los/startup-benchmark/StartupBenchmark.csproj -c Release
dotnet tools/server-los/startup-benchmark/bin/Release/net10.0/StartupBenchmark.dll <runtime-lib-directory> <collision-directory> --verify-rays
```

The JSON reports asset-load time and allocations before the verification queries.
`--verify-rays` checks 512 deterministic static-mesh rays per loaded zone and emits
a digest for comparisons between builds. It also reports how many zone meshes
came from validated binary caches. Keep the asset set, machine and GC settings
constant. Full server startup measurements should use Kiki.

The first load builds caches in `collision/.los-cache`; later loads verify the
source SHA-256, cache format, payload checksum and hierarchy before using them.
Changed source content invalidates its cache even if its size and timestamp are
preserved. Missing, invalid or unwritable caches fall back to source parsing.
SIMD-specific wide nodes are rebuilt for the current machine.

For a read-only production asset directory, prewarm with the matching server
build and ship the generated `.los-cache` directory beside the unchanged meshes.
This helper verifies source hashes and cache checksums and packages directories
as mode 0755 and files as mode 0644:

```powershell
python tools/server-los/startup-benchmark/package-cache.py <collision-directory> <output.tar.gz>
```

The packager leaves older caches on disk and omits those whose source content has
changed or been removed. A current cache with an invalid checksum fails packaging.

Include cache generation time separately from subsequent startup measurements.
Rebuild caches when changing `CacheVersion`, which must be incremented when OBJ
validation, triangle arithmetic or the serialized hierarchy layout changes.
