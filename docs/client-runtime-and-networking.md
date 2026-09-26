# Client startup, networking and packet dispatch

This continues the [loading guide](client-loading-architecture.md) and
[players/objects guide](client-players-and-objects.md) with static findings from
`C:\games\btnew\game1127.dll`, inspected on 26 September 2026. It traces process
entry, socket transport, packet extraction and game dispatch. The client was not
executed. Descriptive function names below are not recovered debug symbols.

## Build and evidence

The file is 5,906,432 bytes, SHA-256
`1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`.
Addresses are preferred virtual addresses for image base `0x00400000`, not file
offsets. Despite its filename, this x86 PE lacks the `IMAGE_FILE_DLL` characteristic.
The [runtime research bundle](research/client-runtime-1127/README.md) contains
the decoded instructions and reproducible table extraction. All addresses and
constants here apply to this exact hash.

During final verification the installed file was replaced with a 5,910,528-byte
build, SHA-256 `3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833`.
The reproduction gate rejected that replacement. The findings and saved evidence
below describe the earlier hash, not the replacement; they require revalidation
before use with the newly installed file.

## Startup and message processing

The PE entry point `0x0247c000` in `.btui` saves flags and general-purpose
registers, calls `LoadLibraryA("btui_game_bridge.dll")`, resolves
`_BtuiStartBridge@0`, and calls it if both lookups succeed. Lookup failures also
continue to the original startup. This proves the bridge hook, not the behavior
of the external bridge itself.

After restoring registers/flags, the stub jumps to `0x7756ad`. This startup path
obtains OS version information, initializes runtime state, reads command-line
and startup information, and calls application entry `0x45408b` at `0x77582c`.
That wrapper calls `0x452cc4` and `0x452e7d`, checks the latter's result, then
calls `0x45331a`. Its exception path labels failures `main thread`; its exit path
decrements a shared counter at `0x0247a000`. The full initialization order inside
those callees remains unresolved.

Message pump `0x454024` calls two preliminary helpers, then loops through
`PeekMessageA`, `GetMessageA`, `TranslateMessage` and `DispatchMessageA`.
Message value `0x12` sets byte `0x0104c0ea`. The routine returns a value captured
from helper `0x731222` before pumping. It therefore must not be mistaken for a
simple clock accessor. Both network-processing loops call it before reading packets.

## Establishing communication

Coordinator `0x443bf2` calls TCP initialization with state object `0x0099e310`,
checks its result, sleeps 500 ms, and obtains the local TCP endpoint through
`0x44d9d1` (`getsockname`, `inet_ntoa`, `ntohs`). It passes the resulting local
address to UDP initialization using state object `0x0099e150`.

It resets all four TCP ring cursors, invokes service-connection routine
`0x4443d3`, pumps messages, and checks flag `0x0104a79c`. Thus `Stream Socket
Opened` does not by itself prove service acceptance, player login or zone creation.
Successful setup installs window timers with IDs `0x0a`/`0x0f` and intervals
5,000/1,000 ms. Their handler semantics are not established here.

TCP initializer `0x44dae1`:

1. Requests Winsock version `0x0101` and creates `socket(2, 1, 0)`.
2. Calls `ioctlsocket` with command `0x8004667e`, value 1; calls `setsockopt`
   with level 6, option 1 and a nonzero four-byte value.
3. Builds the remote endpoint from port word `0x0104a710` via `htons` and address
   string `0x0104a6e8` via `inet_addr`.
4. Registers `WSAAsyncSelect` on window `0x00aa5a70`, message `0x402`, mask 1.
5. Calls `connect`. A -1 result is tolerated only for error 10035 (`0x2733`);
   other errors are logged and return failure.

Socket options are retained numerically to separate instruction evidence from
API interpretation. Send/receive branches likewise treat 10035 as temporary
unavailability rather than connection failure.

## TCP byte rings

Each ring has capacity `0x20000` (131,072 bytes).

| Address | Observed role |
|---|---|
| `0x01007768` | Incoming byte ring |
| `0x01027768` | Outgoing byte ring |
| `0x01047768` | Incoming write cursor |
| `0x0104776c` | Incoming committed read cursor |
| `0x01047770` | Outgoing write cursor |
| `0x01047774` | Outgoing read cursor |
| `0x010477b8` | Contiguous received-frame staging area |
| `0x0104a9c8` | Socket receive scratch area |

`0x44dc8f` calls `recv` once for at most `0x80c` (2,060) bytes with flags zero.
Positive results are copied into the incoming ring, wrapping the write cursor.
Error 10035 returns without disconnecting. Other errors log and call close
helper `0x44dd3d`. A zero-byte receive logs `Stream socket closed by server.`
and closes with reason 2.

Event helper `0x44dabc` checks that the incoming event socket matches its state
object, accepts low-word event value 1, and calls `0x44dc8f`. Other event values
are logged. Receiving socket bytes and extracting application packets are
separate operations.

`0x428074` appends caller bytes to the outgoing ring and invokes `0x44dbf0`.
That drain sends the contiguous portion before wrap, capped at 32,000 bytes per
call. It advances the read cursor by the actual returned byte count. Partial
sends therefore retain their unsent suffix. Error 10035 leaves the cursor
unchanged; another error closes the socket. An empty queue returns success.
A successful drain call does not prove the entire queue has been sent.

## TCP frame extraction

`0x427f4e` starts at the committed incoming cursor and copies a candidate frame
into staging. Its first two bytes form big-endian unsigned payload length `L`;
the target frame size then becomes `L + 3`.

| Inbound TCP offset | Meaning |
|---|---|
| 0–1 | Big-endian payload length `L` |
| 2 | Opcode, after any enabled transform |
| 3 through `L + 2` | `L` payload bytes |

If the ring runs out before completion, it returns zero without advancing the
committed cursor. A later attempt starts there again. A complete frame advances
that cursor, increments the byte counter and fills an intermediate record at
`0x009d9ec0`.

When mode `0x010477ac == 3`, it obtains data through a virtual method on
`0x010477a4` and calls `0x42862c` on the opcode plus payload (`L + 1` bytes).
The length bytes are outside this transform. Its algorithm and session setup
are not established by this trace; this is not proof that all traffic is plaintext
or that a particular cipher is used.

Adapter `0x4281f0` exposes payload, opcode, length and two additional metadata
outputs. It increments the TCP packet counter and records a helper-derived
timestamp. Extra fields in the intermediate record are synthesized locally;
they are not additional inbound TCP wire bytes.

The initial `0x80c` copy limit in `0x427f4e` is replaced by `L + 3` after reading
the length. These slices do not establish comprehensive malformed-length or
ring-overflow protection. Normal framing behavior is not a bounds-safety proof.
These inbound formats also do not specify outbound framing.

## UDP setup, batching and sequence accounting

`0x44d7c3` creates `socket(2, 2, 0)`, requests 32,768-byte buffers through
`setsockopt`, enables the same `ioctlsocket` mode, binds a local address with
port zero, and registers message `0x401` with event mask `0x20`. That registration
is different from TCP's mask 1.

`0x44da6c` wraps `recvfrom`, storing the sender address at state offset `+0x14`.
Errors and nonpositive results become zero. Adapter `0x4280bc` uses the global
UDP object and updates a byte counter. `0x44da2f` wraps `sendto` with the
destination at state offset `+4`, assigned by `0x44d8df` through `htons` and
`inet_addr`.

Loop `0x419bd5` receives up to 10,000 bytes, then repeatedly calls `0x4280da`
with an offset into that datagram. One datagram can therefore hold several
application frames, and one processing pass can drain multiple datagrams.

| UDP frame-relative offset | Meaning |
|---|---|
| 0–1 | Big-endian payload length `L` |
| 2–3 | Big-endian sequence value, after transform if enabled |
| 4 | Opcode, after transform if enabled |
| 5 through `L + 4` | Payload |

The helper requires `L > 0` and `offset + L + 5 <= datagram length`. It returns
the next offset on success, zero on failure. Mode 3 transforms `L + 3` bytes
starting at frame offset 2. It increments the UDP packet counter and invokes
sequence-accounting helper `0x428191`.

That helper compares the sequence to `0x009980f8`, accumulates forward gaps at
`0x0104777c`, recognizes `65535 -> 0`, and has a near-wrap case for previous
values above 65000 and new values below 500. It always stores the new sequence
and returns 1. This establishes loss accounting, not retransmission or rejection
of all stale/duplicate packets.

## Shared game dispatcher

```mermaid
flowchart LR
    TCP[recv: 44dc8f] --> Ring[Incoming ring]
    Ring --> Frame[427f4e: complete frame]
    Frame --> Adapter[4281f0: normalized outputs]
    Adapter --> TLoop[419b45: TCP loop]
    UDP[recvfrom: 44da6c] --> ULoop[419bd5: UDP loop]
    ULoop --> UFrame[4280da: each frame]
    UFrame --> ULoop
    TLoop --> Dispatch[410556: common dispatcher]
    ULoop --> Dispatch
    Dispatch --> Cases[State-dependent opcode cases]
```

Both loops require `0x00998200 == 2` before packet processing. TCP extracts until
no complete frame remains. UDP iterates frames and datagrams. Both pass opcode,
metadata, payload, length and context pointer `0x0104a7f0` to `0x410556`.

The dispatcher has two stages. If `0x0104a794 == 1`, opcodes `0x02..0xfb` first
use the byte selector table at `0x4115aa` and case-address table at `0x4113ea`.
Other states bypass that switch. The common path at `0x410f0c` then examines
the opcode through another comparison tree, including the `0x20..0x2f` table
at `0x4116a6`. Numerous first-stage cases converge on that common path.

[dispatch-map.json](research/client-runtime-1127/dispatch-map.json) records 250
first-stage selector entries and 16 second-table entries. Targets are case
blocks, potentially containing conversions, checks and multiple calls; they are
not necessarily standalone function starts. Shared targets mean entry counts
are not counts of implemented packets. The second table is only part of the
second-stage comparison tree.

The [players/objects guide](client-players-and-objects.md) supplies server packet
semantics and client visual lifetime. This trace connects transport to client
dispatch. Naming every case and following each entity opcode into logical-record
mutations remain outstanding. Server enum names alone do not prove those mappings.

## Closing and investigation boundaries

`0x44dd3d` closes a valid TCP socket, sets its field to -1, stores the supplied
reason at `0x0104a80c`, and clears connection flag `0x0104a79c`. It does not
itself destroy the scene or release every figure. Transport teardown and
world/entity teardown are separate layers.

Socket creation, service acceptance, complete-frame extraction, state-dependent
dispatch and visual creation each prove a different stage. This distinction
helps isolate connection/loading failures without attributing every symptom to
the asset loader.

Still unresolved: full initialization order, timer/window routing, transform
algorithms, complete validation rules, all opcode meanings, outbound framing,
reconnect behavior, and runtime timing/thread ownership.
