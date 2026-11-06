# Old Thidranki inner-door targeting regression

The reported source is region238 (549205,620400,4445), targeting door299041402 at (549204,620477,4445). With 64-unit eye offsets, the ray misses zone299's static mesh and every other door panel, but intersects door-299041402.obj at world (549204.06075,620472.32188,4509), about five units before the target point.

The existing target-geometry exception reached dynamic keep templates but never reached the zone manifest door loop. Forward the selected door into that loop and skip its panel only when DoorMgr resolves the exact target object. Static walls, other doors, coordinate-only rays and rays to non-door targets retain their collision checks. Regular GameDoorBase targets receive the same treatment as GameKeepDoor targets.

Validation: 131 focused LoS unit tests pass, including new tests for self-targeting, non-door targets behind a closed panel, raw rays, duplicate-ID target objects, intervening walls and intervening closed doors.

Kiki environment los-target-door executed seed los-thid-inner-door at the actual screenshot coordinates using the corrected zone299 export. Result: selected door clear=True; target behind door clear=False; raw ray clear=False. The seed does not change the real door's state. It requires the corrected zone299 files in the server collision directory and leaves a Sorcerer targeting the existing door for manual testing.

Production was inspected only. It was running release0.31.84, commit7afc51cf055bc53ff7d9eb0c429fc3c18725d194, with the corrected 20261106-zone299-sector generation. No production assets, door state or service state were changed by this investigation.
