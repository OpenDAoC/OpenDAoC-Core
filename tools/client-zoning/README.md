# Client zoning payload

The 1.127 launcher installs the payload while the x86 game is suspended. It
buffers the UI manager's diagnostic log during re-entry, indexes numbered
sections in the already-loaded map data, and accelerates the world catalog's
whole-buffer zlib decode. The client continues to open and validate its archives,
parse properties, build the scene, and perform the normal server handshake.
A failed fast decode falls through to the original implementation.

From an x86 MSVC developer prompt, install the generator's Python dependencies
with `py -m pip install capstone keystone-engine pefile`. Download the pinned
[libdeflate 1.26 source](https://github.com/ebiggers/libdeflate/releases/download/v1.26/libdeflate-1.26.tar.gz)
and run `py tools/client-zoning/build.py <release-archive>`. The build validates
the archive hash and generates both launchers' payloads. Format the generated
TypeScript with the launcher project's Prettier. The embedded decoder uses
[libdeflate's MIT license](../../apps/launcher/resources/third-party/libdeflate-LICENSE.txt).

Run `py -B tools/client-zoning/test_payload.py` with Node 24, Keystone and
Unicorn to check the mapped payload against synthetic game calls.

The bundled Wine helper uses the same payload as the Windows launcher. The
Linux process-memory fallback applies the one-second delay removal.
