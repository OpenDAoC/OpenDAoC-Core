# Runtime and networking evidence

Read-only static inspection on 26 September 2026. See
[the narrative](../../client-runtime-and-networking.md). The client and bridge
were not executed or modified; no traffic was captured.

| Artifact | Contents |
|---|---|
| `binary.json` | PE identity, imports and selected strings/candidate operands |
| `network-disassembly.txt` | Connection setup, service connection, TCP transport and Winsock thunks |
| `framing-disassembly.txt` | TCP extraction/enqueue, UDP setup and socket wrappers |
| `dispatch-disassembly.txt` | UDP parser, sequence accounting, TCP adapter, startup bridge and CRT entry slice |
| `game-receive-disassembly.txt` | TCP/UDP loops, application wrapper and message pump |
| `opcode-disassembly.txt` | Common dispatcher through return, excluding switch tables |
| `dispatch-map.json` | Primary opcode selector map and secondary 0x20–0x2f table |

Run `reproduce.ps1 -Python <python-executable>` with `pefile` and `capstone`.
Optional `-Binary` selects the input. A SHA-256 gate rejects another build before
interpreting addresses. Output regenerates here using the shared inspector in
`../client-loading-1127/inspect_client.py`.

Slices begin at checked entry/function boundaries. Some end before the containing
function finishes, especially the CRT startup slice. Candidate string references
need instruction-context validation. Switch targets are basic blocks, not debug
symbols; the extractor preserves shared/default targets and assigns no semantic
packet names. No archives, network, database, server build or client execution
are required. This is not an exhaustive decompilation or runtime validation.

Reproduction completed successfully against the recorded hash. During final
verification the installed DLL changed to SHA-256
`3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833`, size
5,910,528 bytes; the gate rejected it before overwriting any evidence. Restore
the original input to reproduce these addresses. The connection-coordinator
slice ends at `0x443f68`; an initial trailing incomplete-instruction note was
removed when its range was tightened to the last decoded boundary.
