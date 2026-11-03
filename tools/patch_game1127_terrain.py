"""Version-specific terrain residency extension used by the Very Far builder.

Pool operand sites are an audited disassembly manifest, not a byte-pattern patch.
All addresses are fixed VAs in the SHA-256-gated 1.127 input.
"""
import json
from pathlib import Path
import struct
from patch_game1127_fixtures import extend_fixtures
from patch_game1127_trees import extend_trees

RADIUS = 13  # 13 * 8192 > 100000, including the player's partial tile.
SLOTS = (2 * (RADIUS + 1) + 1) ** 2 + 1  # retention ring plus null slot
TERRAIN_BATCH = 2  # Bound synchronous mesh work while filling textures promptly.
FIXTURE_BATCH = 1  # Fixture jobs also perform synchronous work when consumed.
STREAM_INTERVAL_MS = 16  # At most one streaming slice per rendered frame at 60 Hz.
POOLS = {
    0x2456d08: 4, 0x2456dd0: 4, 0x2456e98: 4, 0x2456f60: 4,
    0x2457030: 4, 0x24570f8: 16, 0x2457418: 16, 0x2457738: 16,
    0x2457e50: 4, 0x2457f18: 4, 0x2459dc8: 4, 0x2459e90: 4,
    0x2459f60: 4,  # Terrain textures, including the in-world binding path.
}


def extend(read, code, jump, replace, allocate, data, terrain_view):
    fixtures = extend_fixtures(allocate, replace)
    trees = extend_trees(allocate, replace)
    pools = {base: allocate(f"pool_{base:x}", SLOTS * stride)
             for base, stride in POOLS.items()}
    records = allocate("tile_records", SLOTS * 24)
    tile_map = allocate("tile_map", 128 * 128 * 2)
    fixture_map = allocate("fixture_map", 128 * 128)
    fixture_center = allocate("fixture_center", 8)
    stream_pending = allocate("stream_pending", 4)
    terrain_pending = allocate("terrain_pending", 4)
    fixture_retry = allocate("fixture_retry", 4)
    queue = allocate("tile_queue", SLOTS * 8)
    jobs = allocate("tile_jobs", 8 + SLOTS * 16)
    # Stable concentric ordering: never spend the distant-load budget before
    # the player's 5x5 terrain/fixture window has been made resident.
    offsets = sorted(((x, y) for x in range(-RADIUS, RADIUS+1)
                      for y in range(-RADIUS, RADIUS+1)),
                     key=lambda p: (max(abs(p[0]), abs(p[1])), p[0]*p[0]+p[1]*p[1], p))
    order = data("terrain_load_order", b"".join(struct.pack("<ii", *p) for p in offsets))
    sites = json.loads(Path(__file__).with_name("patch_game1127_terrain_sites.json").read_text())
    consumed = set()

    def hook(va, size, asm):
        jump(va, read(va, size).hex(), code(f"terrain_{va:x}", asm))
        consumed.update(range(va, va + size))

    def immediate(va, old, new):
        replace(va, struct.pack("<I", old), struct.pack("<I", new))

    # The native world selector normally runs once per second. During extended
    # loading that made every batch land in one main-thread spike. Wake it at a
    # frame-sized interval while either selector or the native tile queue still
    # has work; once both are idle, preserve the stock one-second cadence.
    hook(0x48ff66, 5, f"""
        cmp dword ptr [{stream_pending}], 0
        jne stream_pending_work
        cmp dword ptr [0x245bff4], 0
        je stream_idle
    stream_pending_work:
        cmp eax, {STREAM_INTERVAL_MS}
        jmp 0x48ff6b
    stream_idle:
        cmp eax, 1000
        jmp 0x48ff6b
    """)

    # Fixture residency is not established when the selector emits a tile job:
    # 0x48ff98 consumes that job later and 0x496e8e performs the allocations.
    # Reset the per-attempt failure latch immediately before that consumer.
    hook(0x48ffb1, 5, f"""
        mov dword ptr [{fixture_retry}], 0
        call 0x496e8e
        jmp 0x48ffb6
    """)

    # Commit fixture_map only after the native consumer has run. If the queue
    # is discarded during a transition, the zero map entry is retried by the
    # next selector pass instead of permanently claiming that fixtures exist.
    # Keep the original count comparison as the final flag-producing
    # instruction because the native `jl` at 0x48ffe7 remains in place.
    hook(0x48ffdc, 11, f"""
        cmp dword ptr [{fixture_retry}], 0
        jne fixture_delivery_clear
        push eax
        push edx
        movzx eax, byte ptr [esi]
        shl eax, 7
        movzx edx, byte ptr [esi+1]
        add eax, edx
        mov byte ptr [{fixture_map}+eax], 1
        pop edx
        pop eax
    fixture_delivery_clear:
        cmp dword ptr [0x245bff4], 10
        mov byte ptr [esi-1], 0
        jmp 0x48ffe7
    """)

    # Retrying a partially populated tile must not duplicate instances that
    # were created before the fixture pool filled.
    hook(0x496eeb, 5, """
        cmp dword ptr [esi+4], 0
        jne 0x497009
        mov ecx, dword ptr [esi]
        mov edx, dword ptr [ebp-0x18]
        jmp 0x496ef0
    """)
    # Both ordinary fixtures and class-1 trees return through this common
    # allocation result. The latter own a separate native instance pool, so
    # watching only the ordinary pool-full branch silently committed partially
    # populated tiles. Release the model reference acquired by 0x494a70 and
    # leave the tile retryable whenever either constructor returns zero.
    hook(0x496fee, 7, f"""
        cmp eax, edi
        mov dword ptr [esi+4], eax
        jne 0x496ff5
        mov dword ptr [{fixture_retry}], 1
        push ebx
        call 0x494ce4
        pop ecx
        jmp 0x497001
    """)

    hook(0x57a57a, 7, f"push {SLOTS}; mov esi, {pools[0x2459f60]}; jmp 0x57a581")

    # C++ array constructors/destructors: both count and pointer must move.
    # Eight short push-count sequences require a trampoline; quadruple-node
    # arrays already use an imm32 count and can be updated in place.
    for site in sites:
        va, oldbase = site["va"], site["value"]
        if oldbase not in pools or not site["before"].startswith("68"):
            continue
        if not (0x798000 <= va < 0x79c000):
            continue
        n = SLOTS * POOLS[oldbase] // 4
        if read(va - 4, 4) == bytes.fromhex("6a326a04"):
            hook(va - 4, 9, f"push {n}; push 4; push {pools[oldbase]}; jmp {va + 5}")
        else:
            assert read(va - 7, 7) == bytes.fromhex("68c80000006a04")
            immediate(va - 6, 200, n)

    # Region shutdown visits the per-slot terrain object at 0x5819cf. Capital
    # unloads can leave small state sentinels in extended entries (the observed
    # crash had slot 53 == 2), so validate both the record and object pointer
    # before the native path dereferences object+0xc0 at 0x581a25.
    hook(0x581a02, 7, f"""
        cmp ecx, {SLOTS}
        jae terrain_object_absent
        push edx
        lea edx, [ecx+ecx*2]
        shl edx, 3
        cmp dword ptr [{records}+edx], 0
        pop edx
        je terrain_object_absent
        mov ebx, dword ptr [{pools[0x2456e98]}+ecx*4]
        cmp ebx, 0x10000
        jb terrain_object_absent
        jmp 0x581a09
    terrain_object_absent:
        jmp 0x581adc
    """)

    # Relocate every reference to the arrays and record fields, including
    # origin shifts, collision queries, node attachment and shutdown paths.
    for site in sites:
        va, value = site["va"], site["value"]
        if va in consumed:
            continue
        if va in (0x57d61d, 0x580b92, 0x57d66f):
            continue  # End of the unrelated two-element pool at 0x2459dc0.
        if va == 0x5818be:  # one-past-end comparison, not next array's base
            new = pools[0x2456e98] + SLOTS * 4
        elif site["pool"] == "records":
            new = records + value - 0xf8d3f8
        else:
            base = int(site["pool"], 16)
            new = pools[base] + value - base
        before = bytes.fromhex(site["before"])
        after = bytearray(before)
        struct.pack_into("<I", after, site["operand_offset"], new)
        replace(va, before, bytes(after))

    for va, old, new in [
        (0x57aff3, 0xf8d8ac, records + SLOTS * 24 + 4),
        (0x57daca, 0xf8d8b0, records + SLOTS * 24 + 8),
        (0x57dc0c, 0xf8d8b0, records + SLOTS * 24 + 8),
        (0x5800df, 0xf8d8a8, records + SLOTS * 24),
        (0x5808e9, 0xf8d8b0, records + SLOTS * 24 + 8),
        (0x57d418, 800, SLOTS * 16),
        (0x57d4cf, 200, SLOTS * 4),
    ]:
        immediate(va, old, new)
    hook(0x57b0e9, 6, f"cmp edi, {SLOTS}; pop ecx; jl 0x57b0e2; jmp 0x57b0ef")
    # Keep the special region-reset traversal at its native 50-slot bound.
    # Unlike the ordinary relocated array lifetimes, extended entries may hold
    # non-pointer state sentinels here and must not enter the object destructor.

    # Replace the byte map with 16-bit IDs. All six map access/clear sites.
    assert fixture_map == tile_map + 32768
    immediate(0x57aad4, 0x1000, 0x3000)
    immediate(0x57aadb, 0xf893f8, tile_map)
    hook(0x57bebf, 6, f"mov word ptr [{tile_map}+eax*2], cx; jmp 0x57bec5")
    hook(0x57da7c, 8, f"push edx; lea edx, [eax+ecx]; mov word ptr [{tile_map}+edx*2], 0; pop edx; jmp 0x57da84")
    hook(0x57db54, 8, f"push eax; lea eax, [edi+ebx]; cmp word ptr [{tile_map}+eax*2], 0; pop eax; jmp 0x57db5c")
    hook(0x57df6f, 8, f"lea edi, [ebx+eax]; movzx edi, word ptr [{tile_map}+edi*2]; jmp 0x57df77")
    hook(0x5800c0, 8, f"add eax, edx; movzx eax, word ptr [{tile_map}+eax*2]; jmp 0x5800c8")

    # Queue records contain a presence flag and tile coordinates, not a slot
    # consumed by the reader. Store 1 explicitly so IDs 256/512/768 aren't zero.
    hook(0x57db76, 6, "mov byte ptr [esi-1], 1; mov al, byte ptr [ebp+8]; jmp 0x57db7c")
    hook(0x57da8c, 5, "mov byte ptr [eax-1], 1; mov cl, byte ptr [edi]; jmp 0x57da91")
    immediate(0x57d971, 0x199, 8 + SLOTS * 8 + 1)
    for va, old, new in [
        (0x48f889, 0xca, (8 + SLOTS * 16) // 4),
        (0x48f88e, 0x2477b28, jobs),
        (0x48ff99, 0x2477999, queue + 1),
        (0x48ffee, 0x2477b29, queue + SLOTS * 8 + 1),
        (0x490019, 0x2477b28, jobs),
        (0x490020, 0xca, (8 + SLOTS * 16) // 4),
        (0x490058, 0x2477cc2, jobs + 8 + SLOTS * 8 + 2),
        (0x490073, 0x2477e52, jobs + 8 + SLOTS * 16 + 2),
        (0x49007a, 0x2477b30, jobs + 8),
        (0x490088, 0x2477998, queue),
        (0x49009c, 0x2477998, queue),
        (0x4900a6, 0x247799c, queue + 4),
        (0x4900b5, 0x2477cc0, jobs + 8 + SLOTS * 8),
    ]:
        immediate(va, old, new)
    hook(0x490090, 5, f"cmp eax, {SLOTS}; jl 0x490085; jmp 0x490095")

    # Legacy modes keep a two-tile load radius and three-tile retention radius.
    hook(0x57d9a2, 5, "mov edx, 3; cmp dword ptr [0x999018], 50000; jne extreme; mov edx, 8; jmp legacy; extreme: cmp dword ptr [0x999018], 100000; jne legacy; mov edx, 14; legacy: cmp ecx, edx; jmp 0x57d9a7")
    # All distant tiles use the existing coarse mesh and release scarce near
    # detail slots, including when a teleport skips across the two-tile ring.
    replace(0x57d9b8, b"\x74", b"\x7d")
    replace(0x57d9bd, b"\x74", b"\x7d")
    hook(0x57dad4, 6, f"""
        pushad
        mov esi, {order}
        mov edi, {order+25*8}
        cmp dword ptr [0x999018], 50000
        jne load_extreme
        mov edi, {order+225*8}
        jmp load_begin
    load_extreme:
        cmp dword ptr [0x999018], 100000
        jne load_begin
        mov edi, {order+len(offsets)*8}
    load_begin:
        xor ebx, ebx
    load_next:
        mov eax, dword ptr [esi]
        add eax, dword ptr [{fixture_center}]
        cmp eax, 127
        ja load_skip
        mov edx, dword ptr [esi+4]
        add edx, dword ptr [{fixture_center+4}]
        cmp edx, 127
        ja load_skip
        mov ecx, eax
        shl ecx, 7
        add ecx, edx
        cmp dword ptr [0xac9b28+ecx*4], 0
        je load_skip
        cmp word ptr [{tile_map}+ecx*2], 0
        jne load_skip
        cmp esi, {order+25*8}
        jb load_tile
        cmp ebx, {TERRAIN_BATCH}
        jae load_deferred
        inc ebx
    load_tile:
        push dword ptr [ebp+0x14]
        push edx
        push eax
        call 0x57be63
        add esp, 12
    load_skip:
        add esi, 8
        cmp esi, edi
        jb load_next
        jmp load_done
    load_deferred:
        mov dword ptr [{stream_pending}], 1
        mov dword ptr [{terrain_pending}], 1
    load_done:
        mov eax, 20000
        cmp dword ptr [0x999018], 50000
        je coverage_extended
        cmp dword ptr [0x999018], 100000
        jne coverage_store
    coverage_extended:
        mov eax, dword ptr [0x999018]
        cmp esi, edi
        jae coverage_store
        mov eax, dword ptr [esi]
        cdq
        xor eax, edx
        sub eax, edx
        mov ecx, eax
        mov eax, dword ptr [esi+4]
        cdq
        xor eax, edx
        sub eax, edx
        cmp eax, ecx
        jge coverage_radius
        mov eax, ecx
    coverage_radius:
        dec eax
        shl eax, 13
        sub eax, 1024
        cmp eax, 8000
        jge coverage_store
        mov eax, 8000
    coverage_store:
        mov dword ptr [{terrain_view}], eax
        popad
        jmp 0x57dba5
    """)
    # Keep the selected fixture range, but stream additions over several
    # selector updates. Removals must remain synchronous: 0x496d9f finds the
    # allocated instances through the old cell's fixture list. Deferring that
    # lookup until after a cell/region transition can leak every old instance
    # and eventually exhaust the relocated fixture pool.
    hook(0x57d95c, 6, f"""
        mov dword ptr [{fixture_center + 4}], eax
        push edx
        mov edx, dword ptr [ebp-0x10]
        mov dword ptr [{fixture_center}], edx
        pop edx
        mov dword ptr [{stream_pending}], 0
        mov dword ptr [{terrain_pending}], 0
        and dword ptr [ebp-0x14], 0
        xor esi, esi
        jmp 0x57d962
    """)
    hook(0x57dc12, 5, f"""
        pushad
        mov edi, dword ptr [ebp+0x10]
        xor eax, eax
        mov ecx, {(8+SLOTS*16)//4}
        rep stosd
        mov edi, dword ptr [ebp+0x10]
        xor ecx, ecx
        mov dword ptr [ebp+0x0c], ecx
        mov dword ptr [ebp-0x14], ecx
        mov ebx, 2
        cmp dword ptr [0x999018], 50000
        jne fixture_extreme_radius
        mov ebx, 7
        jmp fixture_radius_ready
    fixture_extreme_radius:
        cmp dword ptr [0x999018], 100000
        jne fixture_radius_ready
        mov ebx, {RADIUS}
    fixture_radius_ready:
    fixture_next:
        mov eax, ecx
        shr eax, 7
        sub eax, dword ptr [{fixture_center}]
        add eax, ebx
        lea edx, [ebx+ebx]
        cmp eax, edx
        ja fixture_remove
        mov eax, ecx
        and eax, 127
        sub eax, dword ptr [{fixture_center+4}]
        add eax, ebx
        cmp eax, edx
        ja fixture_remove
        cmp word ptr [{tile_map}+ecx*2], 0
        je fixture_remove
        jmp fixture_advance
    fixture_remove:
        cmp byte ptr [{fixture_map}+ecx], 0
        je fixture_advance
        mov byte ptr [{fixture_map}+ecx], 0
        mov edx, dword ptr [ebp-0x14]
        lea edx, [edi+edx*8+{8+SLOTS*8}]
        inc dword ptr [ebp-0x14]
    fixture_emit:
        mov byte ptr [edx], 1
        mov eax, ecx
        shr eax, 7
        mov byte ptr [edx+1], al
        mov eax, ecx
        and eax, 127
        mov byte ptr [edx+2], al
    fixture_advance:
        inc ecx
        cmp ecx, 16384
        jl fixture_next
        mov esi, {order}
        mov ebx, {order+25*8}
        cmp dword ptr [0x999018], 50000
        jne fixture_extreme_order
        mov ebx, {order+225*8}
        jmp fixture_prioritize_terrain
    fixture_extreme_order:
        cmp dword ptr [0x999018], 100000
        jne fixture_prioritize_terrain
        mov ebx, {order+len(offsets)*8}
    fixture_prioritize_terrain:
        cmp dword ptr [{terrain_pending}], 0
        je fixture_add_next
        mov ebx, {order+25*8}
    fixture_add_next:
        mov eax, dword ptr [esi]
        add eax, dword ptr [{fixture_center}]
        cmp eax, 127
        ja fixture_add_advance
        mov edx, dword ptr [esi+4]
        add edx, dword ptr [{fixture_center+4}]
        cmp edx, 127
        ja fixture_add_advance
        shl eax, 7
        add eax, edx
        mov ecx, eax
        cmp word ptr [{tile_map}+ecx*2], 0
        je fixture_add_advance
        cmp byte ptr [{fixture_map}+ecx], 0
        jne fixture_add_advance
        cmp dword ptr [ebp+0x0c], {FIXTURE_BATCH}
        jb fixture_add_emit
        mov dword ptr [{stream_pending}], 1
        jmp fixture_add_advance
    fixture_add_emit:
        mov edx, dword ptr [ebp+0x0c]
        lea edx, [edi+edx*8+8]
        inc dword ptr [ebp+0x0c]
        mov byte ptr [edx], 1
        shr eax, 7
        mov byte ptr [edx+1], al
        and ecx, 127
        mov byte ptr [edx+2], cl
    fixture_add_advance:
        add esi, 8
        cmp esi, ebx
        jb fixture_add_next
        popad
        mov eax, dword ptr [ebp+0x0c]
        test eax, eax
        jmp 0x57dc17
    """)
    return {"slots": SLOTS, "radius": RADIUS, "pools": pools,
            "records": records, "map": tile_map, "queue": queue, "jobs": jobs,
            "fixture_map": fixture_map, "stream_pending": stream_pending,
            "terrain_pending": terrain_pending, "fixture_retry": fixture_retry,
            "fixtures": fixtures, "trees": trees}
