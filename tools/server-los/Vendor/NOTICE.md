# NIF reader provenance

`NiLib` is derived from the existing CEM/MNL reader in Blackthorn's
`blackthorntools/mapgenerator/OpenDAoC-BuildNav/Client/NiLib` source tree.
Existing source comments and identifiers are preserved. This copy removes the
renderer lifecycle and GUI dependencies; it reads NIF payloads only. It does not
contain or use the sibling exporter's legacy `TinyMPK.cs` implementation.

All archive reads are delegated to the separately installed canonical
`tiny-mpk` CLI. No MPK implementation is vendored here.

OpenTK is restored from its NuGet package and is used for its existing math
types and NIF enum mappings. No graphics context is created.

## Licensing status

The supplied local NiLib source tree has no copyright/license headers, and no
LICENSE/COPYING/NOTICE file was found at the supplied `blackthorntools` root.
This provenance notice does not grant a license. Establish the original reader's
license before redistributing this vendored prototype. No license text has been
invented or substituted. OpenTK retains its package-provided license.
