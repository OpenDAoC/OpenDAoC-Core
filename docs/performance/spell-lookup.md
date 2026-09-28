# Clone only the matching spell in FindSpell

`SkillBase.FindSpell(id, line)` previously called `GetSpellList`, cloning every
spell in the line and allocating a growing list before searching for one ID.
Combat, item use, and item inspection call this method. It now searches the
existing cached list under the existing read lock and clones only the first
match. No new cache/index, database query, or invalidation path is introduced.

The first duplicate ID still wins, the returned spell keeps its line-specific
required level, and callers receive a detached instance with the existing shallow
`Spell.Clone` semantics. Missing IDs, absent lines, and null lines retain the
global-index fallback. The fallback remains outside the line read lock. Clone
exceptions and invalid line-key exceptions release the lock through `finally`.
`GetSpellList` itself and its other callers are unchanged.

## Results

Real Release `SkillBase.FindSpell` implementations were measured at baseline
`bd6484fbbd486bf4575ed31b2405337fc5113aaa` and with this method change. Both runs
loaded the identical benchmark DLL and used ordinary production `Spell` objects
and `Spell.Clone`. The loop validates IDs and line levels, mutates each returned
instance, and checks the accumulated result so returning a shared cached object
or the wrong global variant cannot appear as a speedup.

The table pools two runs per revision in before/after/after/before order, giving
18 samples per row. Values are medians; full minimum/maximum distributions and
all control cases are in [the results table](spell-lookup-results.md).

| Line size | Lookup | Before µs/op | After µs/op | Speedup | Bytes/op before → after |
| ---: | --- | ---: | ---: | ---: | ---: |
| 37 | Last entry | 1.717 | 0.106 | 16.25× | 8,840 → 208 |
| 266 | Last entry | 12.605 | 0.451 | 27.97× | 63,712 → 208 |
| 2,152 | Last entry | 98.776 | 3.434 | 28.77× | 513,416 → 208 |
| 2,152 | Missing everywhere | 103.846 | 3.420 | 30.37× | 513,416 → 0 |

First and middle hits, fallback to the global index, empty/tiny lines, unknown
lines, and null lines are also measured. Null-line lookup already bypassed the
line clone and remains a useful control: allocation stays 208 bytes. All 32
workload checksums matched in both run orders. A hit allocates one 208-byte Spell
on this runtime; a complete miss allocates nothing after warmup.

The synthetic sizes are grounded in the audit's read-only production `linexspell`
aggregate on 2026-09-27: Mundane Poisons has 37 rows / 37 distinct IDs, Potions
266 / 260, and Item Effects 2,152 / 2,151. These are relation counts, not captured
runtime-cache contents: scripts, reloads, or missing spells can change the live
list. Synthetic data and identifiers are used throughout; no production rows or
traces are committed. Duplicate ordering has separate semantic test coverage.

The historical sample attributed 93.73 ms of CPU over 30 seconds to the whole
`GetSpellList` method. That includes callers outside FindSpell and is motivation,
not a measurement of this change's production savings. These are isolated lookup
measurements, not deployed before/after results or whole-server projections.
Last/missing lookups still scan the cached list; their complexity is O(line size).
The benchmark is sequential; concurrent reload safety is tested separately, and
multiplayer contention/GC behavior is not simulated.

## Environment and reproduction

Windows 11 Home 10.0.26200, AMD Ryzen 5 5600X (6 cores / 12 logical processors),
.NET runtime 10.0.12, SDK 10.0.401, Release, default tiered compilation. Each case
has at least two warmup runs and 150 ms of warmup before nine measured repetitions.
Iteration count is `clamp(262144 / max(lineSize, 1), 64, 16384)` per repetition,
identical for both implementations. Setup, forced GC, and serialization are
outside timing. Allocations use `GC.GetAllocatedBytesForCurrentThread`; timing
includes the same validation and clone mutation loop on both sides.

Use isolated baseline and candidate checkouts. Copy the same benchmark directory
to the baseline checkout, build each revision to a separate output directory, and
keep all heavy audit processes serialized with the Windows mutex
`Local\BlackthornPerfAuditBenchmarks20260927`. The supplied run script acquires it.
Build/test commands should acquire the same mutex when other audits are active.

```powershell
# Baseline checkout at bd6484fbbd486bf4575ed31b2405337fc5113aaa:
dotnet build Tests/Benchmarks/SpellLookupBenchmark/SpellLookupBenchmark.csproj -c Release -o artifacts/spell-lookup/before
# Candidate checkout:
dotnet build Tests/Benchmarks/SpellLookupBenchmark/SpellLookupBenchmark.csproj -c Release -o artifacts/spell-lookup/after

# Use absolute assembly paths if the outputs are in different checkouts.
& Tests/Benchmarks/SpellLookupBenchmark/Run.ps1 -Assembly artifacts/spell-lookup/before/SpellLookupBenchmark.dll -Output before.jsonl -Samples 9
& Tests/Benchmarks/SpellLookupBenchmark/Run.ps1 -Assembly artifacts/spell-lookup/after/SpellLookupBenchmark.dll -Output after.jsonl -Samples 9
& Tests/Benchmarks/SpellLookupBenchmark/Run.ps1 -Assembly artifacts/spell-lookup/after/SpellLookupBenchmark.dll -Output after-repeat.jsonl -Samples 9
& Tests/Benchmarks/SpellLookupBenchmark/Run.ps1 -Assembly artifacts/spell-lookup/before/SpellLookupBenchmark.dll -Output before-repeat.jsonl -Samples 9
& Tests/Benchmarks/SpellLookupBenchmark/Compare.ps1 -Before before.jsonl,before-repeat.jsonl -After after.jsonl,after-repeat.jsonl
```

For the reported run the updated harness DLL was copied into the saved baseline
output, without replacing its GameServer DLL. This ensures byte-identical harness
code despite changing the line-size matrix after the baseline build. SHA-256:

| Artifact | SHA-256 |
| --- | --- |
| Harness, both outputs | `FE4648DB658170E053E343AAD7363E6246CFF69B4D1401BDD3FC1B8C92416583` |
| Baseline GameServer | `7C90C5909F538998A02EF652AADF9CD60C9A6E5B307AC7666C81424C318916C5` |
| Fixed GameServer | `549798CB64DCB329922F5EE9C5F4D9DF2BD849D2407F01D720C7EBCCBD426675` |

Raw synthetic results: [before](spell-lookup-data/before.jsonl),
[after](spell-lookup-data/after.jsonl),
[after repeat](spell-lookup-data/after-repeat.jsonl),
[before repeat](spell-lookup-data/before-repeat.jsonl).

## Correctness validation

Release builds pass. All 14 new `SkillBaseFindSpellTests` pass against both the
unchanged baseline GameServer DLL and the fixed DLL. The fixed run also passes
five existing Spell Director tests (19 total). Coverage includes first/middle/
last matches, first duplicate, line-level precedence, detached returned instances,
all fallback forms, strict line membership, exception propagation and lock
release, a writer blocked until cloning completes, concurrent replacement/removal,
and the existing public line-update API.

```powershell
dotnet test Tests/UnitTests/blackthorn/Blackthorn.UnitTests.csproj -c Release --filter 'FullyQualifiedName~SkillBaseFindSpellTests|FullyQualifiedName~SpellDirectorXmlLoaderTests'
```

The audit's unrelated full xUnit baseline has 1,784 passes and 61 failures. This
validation does not claim those existing failures are repaired.
