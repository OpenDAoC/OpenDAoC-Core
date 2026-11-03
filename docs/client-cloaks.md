# Client cloaks: rendering and creating new models

This documents the September 2026 cloak work against the local DAoC client at `C:\games\btnew`, using `game1127.dll` and modern Catacombs (`fig3`) figures. It is a record of that client build, not a universal specification for all DAoC clients. Virtual addresses below are specific to the investigated executable.

Model **4823 was confirmed working in-game by the user**, after selection, attachment, archive lookup, and render naming were corrected. Models **4824 and 4825** were subsequently installed and rebuilt at normal length; their files passed offline validation, but the final full-length shapes have not been confirmed in-game. Classic figure appearance, animation across every figure, and dye behavior have not been exhaustively validated.

## Installed examples

| Object model ID | Cloak variant | Geometry archive | Shape |
| --- | --- | --- | --- |
| 559 | Original standard cloak path | Original figure archives | Original full-length grey cloak |
| 4823 | 9 | `figures/fig3/fig029.mpk` | Half-length cloak with lightly cut hem |
| 4824 | 10 | `figures/fig3/fig030.mpk` | Raven Point: full-length source, tapered sides, long centre point |
| 4825 | 11 | `figures/fig3/fig031.mpk` | Split Tail: full-length source, two long tails, deep centre cut |

Each custom variant contains **41 figure meshes covering 183 figure-map rows**. The full-length designs retain the original length envelope and cut material from the hem; every point of the new hem is not necessarily as low as the original straight hem.

These are local client modifications. Documenting them here does not distribute the modified executable, archives, or tables through the launcher. The repository's `GameServer/blackthorn/client/gamedata` tables must not be assumed to contain these local additions. Object model IDs, texture IDs, figure IDs, part IDs, and cloak variant numbers are separate namespaces.

## How the client resolves a cloak

1. The equipped item's model selects a row in `objects.csv` inside `gamedata.mpk`.
2. The cloak selector reads its cloak type/variant and considers hood and cloak visibility state.
3. The assignment path stores the resolved variant in the character's cloak field.
4. For the character's figure, part type **7** selects the cloak row in `fig3map.csv`. The variant column supplies a figure-part ID.
5. `fig3parts.csv` resolves that part ID to a NIF name and archive number under `figures/fig3`.
6. The client loads the NIF and searches its hierarchy for the registered geometry name before attaching the skinned part.
7. Attached geometry receives a runtime name such as `Cloak1`. Native cloak texture/render handling finds geometry by this name and applies the item's texture state.

There are two distinct names: the **asset name** used to find the shape inside its NIF, and the **runtime render name** used after attachment. Keeping a custom asset name while assigning runtime name `Cloak1` is what allows custom geometry to use the existing texture updater.

### Table fields

All indices below are **zero-based CSV column indices**. Use a CSV parser and preserve empty fields and the two header rows.

| Table | Index | Meaning used by this implementation |
| --- | --- | --- |
| `objects.csv` | 0 | Object model ID |
| | 1 | Display/description text |
| | 11 | Legacy cloak texture ID: 762 for this source |
| | 16 | Cloak variant: 9, 10, or 11 for the custom models |
| | 72 | Modern cloak texture ID: 4976 for this source |
| `fig3parts.csv` | 0 | Figure-part ID |
| | 1 | Description |
| | 2 | NIF filename stem / internal geometry name |
| | 3 | Expansion field; preserve source value (4 in these additions) |
| | 4 | Test/status field; preserve source value (1 in these additions) |
| | 5 | Archive number; 30 resolves to `fig030.mpk` |
| | 6 | Double-sided field; preserve source value |
| `fig3map.csv` | 0 | Figure ID |
| | 1 | Part type; 7 is cloak |
| | 2 | Description |
| | `variant + 2` | Part ID for that variant |

Thus variant 1 uses column 3, variant 9 uses column 11, variant 10 uses column 12, and variant 11 uses column 13. Different figures may share a mesh: copy the existing mapping relationships instead of assuming one mesh per figure.

### ID limits and allocation

The investigated client has a figure-part limit of **1900 (`0x76c`)**. Allocate only unused positive part IDs below 1900. Reserve IDs from both `fig3parts.csv` and **every variant column of `fig3map.csv`** before looking for free IDs. Some source part identifiers contain decimals; the scripts reserved their integer portions using `int(float(value))`. Existing duplicate definitions must be investigated, not silently rewritten.

Model 4823 used parts 1804–1844. Adding the next two shapes required finding holes below the limit, rather than appending past the highest ID. Only 85 free IDs were found at that point and 82 were consumed. Recount against the actual target tables before adding another variant; do not assume space remains for another complete figure set.

Revising 4824 or 4825 can reuse its existing part IDs, names, archive, and mappings. A new variant needs its own allocation and compatible executable support.

## Executable behavior and required fixes

Adding CSV rows alone was insufficient. Three separate native behaviors needed correction. Preserve all other client modifications and verify expected bytes before patching. Convert virtual addresses to file offsets through the PE section table; do not assume a constant offset works for every location or build.

| Location in investigated build | Original behavior / correction |
| --- | --- |
| Selector routine `0x4245FD`; branch `0x424618` (file offset `0x24618`) | Nonzero types other than 3 were collapsed to standard variant 1 or 2 according to hood state. `74 18` (`JE`) became `7D 18` (`JGE`), preserving types 3 and above. |
| Assignment decision block beginning `0x424AEB`; hook `0x424B5B`, cave `0x79BAD0` | Only standard types were assigned. Custom type 9 could leave the character cloak field at its old value, usually zero. The hook preserves standard behavior and assigns custom types to character offset `+0x1920`, preserving EAX and EDX. |
| Attached-name formatter hook `0x476C1C`; cave `0x79BB80`; resume `0x476C22` | For part 7 and variants 9–11, formats the attached name as `Cloak1` while leaving geometry selection on the custom variant. Other part/variant combinations retain their prior behavior. |

The assignment hook replaced the original 11-byte sequence `39 55 F8 75 06 89 96 20 19 00 00`. The formatter hook replaced `FF 75 18 FF 75 0C`. These signatures are diagnostic context, not a complete patch installer.

The native texture updater around `0x4220F2`–`0x422227` explicitly targets `Cloak1`, `Cloak2`, and `Cloak3`. A visible shape named `Cloak9` was left with no base texture after native render-state setup. Mapping its attached name to `Cloak1` fixed this. The NIF hierarchy lookup used during attachment was identified at `0x483AC8`.

The current render-name rule covers **only variants 9–11**. Do not assume that variant 12 works because the selector and assignment accept larger values. Extend and validate the formatter rule as part of introducing another custom variant. These custom cloaks stay hood-down for either hood toggle state; cloak hiding is retained. Separate custom hood-up support has not been implemented.

Existing validation included 18,740 selector comparisons against existing object behavior, combined selector/assignment checks for all 16 standard type/hood/hidden combinations, and 1,540 formatter combinations (11 parts × 35 variants × 4 modes). Those checks establish native decision behavior, not visual correctness.

Code caves must be checked for ownership and capacity. Other local modifications already used nearby padding, including `0x79BB00`; a region that was once empty is not necessarily free in the current binary. Never install an old staged executable over a newer client just to obtain the cloak patches.

## NIF and archive requirements

### Names and archive ordering

Use **lowercase throughout** for custom NIF filenames, `fig3parts.csv` filename stems, and internal `NiTriShape` / `NiTriStrips` names. For example:

```text
Archive:       figures/fig3/fig030.mpk
Filename:      bt_pointed_cloak01_bri_m.nif
Table stem:    bt_pointed_cloak01_bri_m
Geometry name: bt_pointed_cloak01_bri_m
Runtime name:  Cloak1 (assigned by the patched client)
```

A correct filename with the original internal `Cloak01_*` name caused invisible geometry. Separately, tiny-mpk's case-sensitive ordering disagreed with the client's case-insensitive binary search when filenames mixed case. Live inspection found exactly eight missing parts; simulating that lookup reproduced all eight misses. Lowercasing all names made all 41 lookups succeed. A valid archive CRC does not establish client lookup compatibility.

### Geometry, skinning, and textures

The source meshes use NIF **10.1.0.0** and include both triangle shapes and strips. Preserve node transforms, UVs, material/render properties, skin instances, bone metadata, and partition data. Some source bone references are resolved by the client; do not treat every null reference as a broken skeleton.

For these source meshes, the scripts normalized vertical orientation with:

```python
sign = -1 if shape.rotation.m_33 > 0 else 1
z = vertices[:, 2] * sign  # smaller values at the top, larger at the hem
```

This assumes the source orientation already checked by the scripts; it is not a general rule for arbitrary NIFs. The Briton male source height was approximately 55.52 local units.

For full-length hem changes, begin with the **original full-length source and original skin weights/partitions**. The final 4824/4825 revision preserves the upper 45% and blends the cuts into the lower cloth. Do not stretch a shortened, reweighted mesh back to full length.

For substantial shortening, influences may need to change to match the new physical positions. The half-length implementation preserved the top quarter and compressed the remainder by a factor of three, then blended influences from four nearby original vertices, kept at most four bone influences, normalized them, and updated both `NiSkinData` and skin partition weights/index mappings. Changing only one representation can leave inconsistent animation data.

After editing, recompute normals, geometry centre/radius, and skin-bone bounding spheres in the appropriate bone space. Validate finite coordinates, triangle indices, weight sums, and partition consistency after serializing and reopening every NIF.

The examples retain model 559's texture IDs and UVs. Its modern `Cat_cloak2.dds` was extracted from `items/pskins/pskin041.mpk`. An unchanged copy was installed as `items/bt_halfcut_cloak.dds`, and the custom NIFs include an explicit `NiTexturingProperty` pointing to:

```text
C:\games\btnew\items\bt_halfcut_cloak.dds
```

That absolute path is a **local-installation dependency**, not a portable distribution convention. Embedded properties alone did not fix the black cloak: the native client replaced the source texture state during attachment. The runtime naming fix remains essential. Do not infer from the earlier experiment notes that adding an explicit texture property bypasses native texture assignment.

## Workflow: create another cloak

1. **Snapshot the actual target.** Preserve `gamedata.mpk`, affected figure archives, and the executable if it will change. Record hashes. Extract current tables through tiny-mpk; do not start from an old work-folder snapshot.
2. **Choose the scope.** A new shape for an existing custom model can reuse its registrations. A new model/variant needs a free object ID, variant column, sufficient part IDs, an unused archive number, and any required render-name extension.
3. **Trace the source mappings.** Starting with the source cloak's variant, collect the part IDs referenced by cloak rows. Resolve names and archives through `fig3parts.csv`, then extract those NIFs. The 559-derived modern set had 41 meshes and 183 mappings; derive counts from the target rather than hardcoding them for unrelated sources.
4. **Edit every supported mesh.** Use matching full-length race/figure sources, preserve the rig, adjust the silhouette, refresh normals/bounds, and update weights/partitions if needed. Assign unique lowercase names matching the future table stems.
5. **Register the assets.** Clone the source object row, changing only the intended model ID, description, and variant while retaining its texture fields. Add the new part rows and fill the corresponding variant column in the cloak map rows. Preserve unrelated rows and fields.
6. **Package and reload.** Pack a flat folder containing only the intended NIF entries. Update a staged copy of `gamedata.mpk` with the changed CSVs. Verify, extract again, and compare payloads through tiny-mpk.
7. **Validate client decisions.** For a new variant, check selection, assignment, and runtime naming together. Preserve all standard behavior. Verify the expected archive names, part-ID bounds, case-insensitive lookup, internal shape names, and complete figure coverage.
8. **Install the validated package.** Recheck source hashes to detect intervening changes, preserve backups, copy the staged files, and compare installed hashes. Close the client before replacing its executable; never force an overwrite of a locked file. Restart to reload tables and meshes.
9. **Check in-game.** Equip the model and inspect its texture, silhouette, animation, front/back visibility, cloak hiding, hood behavior, and dyes. Test multiple races/sexes and supported figure modes. Treat classic figures as unvalidated unless separately implemented and tested.

The client model registration does not itself create a server item. A server item must reference the registered object model ID, and other players need the same compatible client assets to see it correctly.

### Required archive tooling

Use **tiny-mpk exclusively** for all DAoC MPK reads and writes. The canonical project is `D:\Projects\blackthorn\zoneeditor\tinympk`; build `TinyMpk.csproj` in Release if the DLL is missing or stale. Do not substitute a ZIP tool, another MPK library, or an ad hoc parser.

Example staging commands (choose an actually unused archive number for a new variant):

```powershell
$TinyMpkDll = 'D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll'
$CloakStage = 'C:\games\btnew\mod-work\new-cloak'

dotnet $TinyMpkDll verify C:\games\btnew\gamedata.mpk
dotnet $TinyMpkDll extract C:\games\btnew\gamedata.mpk -o "$CloakStage\tables-before"
# Author the NIFs in a flat meshes folder and the changed CSVs in tables-edited.
dotnet $TinyMpkDll pack "$CloakStage\meshes" -o "$CloakStage\fig032.mpk"
dotnet $TinyMpkDll verify "$CloakStage\fig032.mpk"
dotnet $TinyMpkDll info "$CloakStage\fig032.mpk"
dotnet $TinyMpkDll list "$CloakStage\fig032.mpk" -v
dotnet $TinyMpkDll extract "$CloakStage\fig032.mpk" -o "$CloakStage\meshes-roundtrip"

Copy-Item -LiteralPath C:\games\btnew\gamedata.mpk -Destination "$CloakStage\gamedata.mpk"
dotnet $TinyMpkDll add "$CloakStage\gamedata.mpk" "$CloakStage\tables-edited\objects.csv" "$CloakStage\tables-edited\fig3parts.csv" "$CloakStage\tables-edited\fig3map.csv"
dotnet $TinyMpkDll verify "$CloakStage\gamedata.mpk"
dotnet $TinyMpkDll extract "$CloakStage\gamedata.mpk" -o "$CloakStage\tables-after"
```

The archive's internal name must match its filename. `pack` derives that name from the output filename. `add` mutates its target, so use a staged copy. Check each command's exit code and compare all extracted entries, including unchanged ones, before installation. `fig032` above is only an example, not a reservation or a claim that another complete variant fits the remaining part-ID space.

## Troubleshooting by symptom

| Symptom | What to inspect first |
| --- | --- |
| Custom model still shows original full-length cloak | Selector collapsed the custom type to 1/2; wrong variant column; stale loaded tables. |
| Cloak completely absent | Character variant assignment; map coverage; part limit; exact internal shape name; archive lookup. |
| Works on some figures but not others | Missing mappings/meshes and mixed-case archive ordering. |
| Correct silhouette but completely black | Attached runtime name and native base-texture binding. A white material or explicit source DDS does not prove the native texture updater found the shape. |
| Animation stretches or deforms badly | Weights relative to new vertex positions; skin partition weights and bone indices; source transforms. |
| Cloak disappears at certain views or poses | Geometry/skin bounds and culling properties; inspect in-game before concluding. |
| Files validate but game still shows old behavior | Restart the actual target client and verify installed paths/hashes; distinguish disk assets from cached runtime state. |

Report validation in three separate categories: **container** (tiny-mpk reload), **payload/native decisions** (NIF/table/emulator checks), and **runtime** (actual client rendering). Passing the first two does not imply the third.

## Local implementation references and rollback

The original work folder is `C:\games\btnew\mod-work\cloak559`. These are local artifacts, not repository dependencies or reusable installers:

| File | Purpose |
| --- | --- |
| `build_cloak.py`, `build-report.json` | Original shortening, reweighting, source mesh inventory, and mapping counts |
| `build_shapes.py` | Initial short 4824/4825 generation and part-ID allocation |
| `build_full_shapes.py` | Final full-length source-based rebuild of 4824/4825 |
| `install_full_shapes.py` | Staged archive/table comparison, backups, hash checks, installation |
| `prepare_shape_client.py` | Extension of the existing render-name fix to variants 9–11 and formatter emulation |
| `README.md` and `*-report.json` | Investigation history and installation evidence |
| `full-shapes-20260905-002307` | Final full-length package, 82-mesh report, before/after payloads, preview, installation record |

The scripts encode the state of a particular installation. Some assert that models do not yet exist, others expect an earlier patch signature, and some consume older table snapshots. Read and adapt them before reuse; do not run them blindly against a current client. Their historical notes include provisional conclusions later superseded by the native render-name finding.

The final full-length revision backup is `C:\games\btnew\codex-backups\full-cloak-shapes-20260905-002446`, containing the prior `fig030.mpk`, `fig031.mpk`, and `gamedata.mpk`. Restoring that set reverts to the previous short shapes without changing the executable. For a later client with unrelated updates, merge only the intended cloak changes instead of restoring an old whole `gamedata.mpk`. Full removal of custom variants also requires coherent restoration of their registrations and executable support from the corresponding earlier backups.
