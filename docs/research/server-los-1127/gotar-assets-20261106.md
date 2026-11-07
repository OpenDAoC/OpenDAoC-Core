# Gotar collision coverage recovery

Gotar (zone103, region240) was excluded because csv103.mpk is a zero-byte override placeholder in the installed client. Its DAT archive contains the required terrain, sector metadata, fixture and model tables. The exporter aborted at the empty override instead of continuing to DAT.

Skip only zero-byte csvNNN.mpk candidates while retaining their empty-file hashes as provenance. Nonempty corrupt CSV archives and empty DAT archives still go through canonical tiny-mpk and remain errors. The independent terrain auditor uses the same empty-override rule.

Validation: Release exporter build has zero warnings/errors; four empty-CSV regression checks pass; ten routing checks pass. The complete Gotar export contains 159,890 static triangles and one 48-triangle door mesh (door103095501), with zero diagnostics. The independent grounding audit compares all height/water cells without differences or errors. All archive reads use canonical tiny-mpk.

Game-live generation /opt/blackthorn-los/generations/20261106-gotar adds four runtime files and retains the corrected Old Thidranki generation as its base. Actual runtime parsers validate all 93 zone manifests, 374 zone/door meshes, 56 grounding grids and 175 keep templates. All 839 asset hashes and service-user read permissions were verified.

The current symlink selects this generation for the next planned restart, following the user's existing restart preference. The running service remained active with PID3573648; no restart or in-memory reload was performed. Gotar continues to use client fallback until that restart loads the new assets.

A manual seed, los-gotar-coverage, is supplied near the production-verified Fort Atla Bind Stone. It has not been executed in this investigation. The gotar-los environment remains stopped.
