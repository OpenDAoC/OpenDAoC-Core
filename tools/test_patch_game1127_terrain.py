"""Execute the native terrain selector and patched buffers with mocked mesh I/O.

Usage: python tools/test_patch_game1127_terrain.py ORIGINAL_BACKUP
No game process is launched or modified.
"""
import struct
import unittest

from unicorn import UC_HOOK_CODE
from unicorn.x86_const import *
import test_patch_game1127_very_far as clip
from test_patch_game1127_very_far import STACK, STOP, DISTANCE
from patch_game1127_terrain import (FIXTURE_BATCH, POOLS, RADIUS, SLOTS,
                                    STREAM_INTERVAL_MS, TERRAIN_BATCH)
from patch_game1127_trees import TREE_SLOTS


class TerrainTests(clip.ClipPatchTests):
    def test_stream_timer_is_fast_only_while_work_is_pending(self):
        u = self.machine()
        pending = self.report["terrain"]["stream_pending"]
        for is_pending, elapsed, should_wait in (
                (0, 999, True), (0, 1000, False),
                (1, STREAM_INTERVAL_MS - 1, True),
                (1, STREAM_INTERVAL_MS, False)):
            self.put(u, pending, is_pending)
            self.put(u, 0x245bff4, 0)
            u.reg_write(UC_X86_REG_EAX, elapsed)
            self.run_code(u, 0x48ff66, 0x48ff70)
            flags = u.reg_read(UC_X86_REG_EFLAGS)
            signed_less = bool(flags & (1 << 7)) != bool(flags & (1 << 11))
            self.assertEqual(signed_less, should_wait)

        # The selector can finish emitting its last tile while the native
        # queue still owns that job. Keep the frame cadence fast until the
        # client has consumed it; otherwise fixture work falls back to one
        # job per second after movement or a teleport.
        for elapsed, should_wait in (
                (STREAM_INTERVAL_MS - 1, True),
                (STREAM_INTERVAL_MS, False)):
            self.put(u, pending, 0)
            self.put(u, 0x245bff4, 1)
            u.reg_write(UC_X86_REG_EAX, elapsed)
            self.run_code(u, 0x48ff66, 0x48ff70)
            flags = u.reg_read(UC_X86_REG_EFLAGS)
            signed_less = bool(flags & (1 << 7)) != bool(flags & (1 << 11))
            self.assertEqual(signed_less, should_wait)

    def test_fixture_pool_allocation_above_old_limit_and_at_capacity(self):
        f = self.report['terrain']['fixtures']
        for first_free in (1, 4999, 5000, 8580, f['slots']-1, f['slots']):
            u = self.machine()
            # Native allocator starts with slot 1. Make every earlier slot
            # occupied, including all of the old 5,000-slot capacity.
            occupied = struct.pack('<5I', 0, 1, 0, 0, 0)
            u.mem_write(f['base']+20, occupied * (first_free-1))
            frame = STACK+0x1000
            u.reg_write(UC_X86_REG_EBP, frame)
            u.reg_write(UC_X86_REG_EBX, 0)
            u.reg_write(UC_X86_REG_EDI, 1)
            u.emu_start(0x478333, 0x47834f, count=500_000)
            self.assertEqual(u.reg_read(UC_X86_REG_EIP), 0x47834f)
            self.assertEqual(u.reg_read(UC_X86_REG_EDI), first_free)
            destination = 0x478357 if first_free == f['slots'] else 0x47835e
            self.run_code(u, 0x47834f, destination)

    def test_fixture_getter_and_array_lifetimes(self):
        f = self.report['terrain']['fixtures']
        for slot in (1, 4999, 5000, 8580, f['slots']-1):
            u = self.machine()
            self.put(u, f['base']+slot*20+4, 0x12345678)
            u.reg_write(UC_X86_REG_EAX, slot)
            self.run_code(u, 0x477a5b)
            self.assertEqual(u.reg_read(UC_X86_REG_EAX), 0x12345678)
        for start, end in ((0x7971ac, 0x7971b8), (0x79a730, 0x79a73c)):
            u = self.machine()
            self.run_code(u, start, end)
            sp = u.reg_read(UC_X86_REG_ESP)
            self.assertEqual(tuple(self.get(u, sp+i) for i in (0,4,8)),
                             (f['base'], 20, f['slots']))
        # Adjacent 1,000-entry model cache is a separate pool.
        for va in (0x7971da, 0x79a74e):
            self.assertEqual(self.pe.get_data(va-clip.BASE,5), bytes.fromhex('6858360002'))

    def test_separate_tree_pool_allocation_and_lifetimes(self):
        trees = self.report["terrain"]["trees"]
        for first_free in (1, 4999, 5000, 8580, trees["slots"] - 1,
                           trees["slots"]):
            u = self.machine()
            u.mem_write(trees["base"] + 16,
                        struct.pack("<4I", 1, 0, 0, 0) * (first_free - 1))
            u.emu_start(0x4a5ec7, STOP, count=500_000)
            self.assertEqual(u.reg_read(UC_X86_REG_EIP), STOP)
            expected = 0 if first_free == trees["slots"] else first_free
            self.assertEqual(u.reg_read(UC_X86_REG_EAX), expected)

        for start, stop in ((0x797a0a, 0x797a16), (0x79ac34, 0x79ac40)):
            u = self.machine()
            self.run_code(u, start, stop)
            sp = u.reg_read(UC_X86_REG_ESP)
            self.assertEqual(tuple(self.get(u, sp + i) for i in (0, 4, 8)),
                             (trees["base"], 16, TREE_SLOTS))

        # The old tree pool is also the boundary between two unrelated arrays.
        # Their loops and the following template array must retain that address.
        for va in (0x4a566a, 0x4a5721, 0x4a575c):
            self.assertEqual(self.pe.get_data(va - clip.BASE, 4),
                             struct.pack("<I", 0x22fd2f0))
        for va in (0x4a6510, 0x4a66d5, 0x4a6d65, 0x4a6e19,
                   0x797a39, 0x79ac53):
            self.assertEqual(self.pe.get_data(va - clip.BASE, 4),
                             struct.pack("<I", 0x2310b70))

    def test_view_eases_outward_but_never_exceeds_ready_terrain(self):
        u = self.machine()
        view = self.report["symbols"]["terrain_view"]
        frame = STACK+0x1000
        u.reg_write(UC_X86_REG_EBP, frame)
        u.reg_write(UC_X86_REG_EDI, 0)
        self.put(u, DISTANCE, 100000)
        for ready, current, expected in ((100000, 16000, 16256), (8000, 50000, 8000),
                                         (100000, 99900, 100000), (0, 0, 20000)):
            self.put(u, view, ready)
            self.put(u, view+4, current)
            self.put(u, frame-8, 16000)
            self.run_code(u, 0x48e505, 0x48e528)
            self.assertEqual(self.get(u, frame-8), expected)

    def test_crashed_texture_binding_path_uses_expanded_pool(self):
        for slot in (49, 50, 255, 256, 308, 512, SLOTS - 1):
            u = self.machine()
            frame = STACK + 0x1000
            self.put(u, frame + 8, slot)
            self.put(u, frame - 0x38, 0x3200800)
            u.reg_write(UC_X86_REG_EBP, frame)
            # Poison the old out-of-bounds address, as in the crash dump.
            self.put(u, 0x2459f60 + slot * 4, 1)
            new_pool = self.report["terrain"]["pools"][0x2459f60]
            seen = []
            def bind(u, address, size, context):
                if address == 0x68d3d0:
                    sp = u.reg_read(UC_X86_REG_ESP)
                    seen.append((self.get(u, sp+4), self.get(u, sp+8)))
                    self.native_return(u)
            u.hook_add(UC_HOOK_CODE, bind)
            self.run_code(u, 0x57fae6, 0x57fb01)
            self.assertEqual(seen, [])
            self.put(u, new_pool + slot*4, 0x3200900)
            self.run_code(u, 0x57fae6, 0x57fb01)
            self.assertEqual(seen, [(0x3200800, 0x3200900)])

    def test_texture_reset_visits_every_expanded_slot(self):
        u = self.machine()
        pool = self.report["terrain"]["pools"][0x2459f60]
        seen = []
        def release(u, address, size, context):
            if address == 0x49db3b:
                seen.append(u.reg_read(UC_X86_REG_ECX))
                self.native_return(u, 4)
        u.hook_add(UC_HOOK_CODE, release)
        self.run_code(u, 0x57a56f)
        self.assertEqual(seen, [pool+i*4 for i in range(SLOTS)])

    def test_native_job_queue_beyond_255(self):
        u = self.machine()
        t = self.report["terrain"]
        frame = STACK + 0x1000
        u.reg_write(UC_X86_REG_EBP, frame)
        u.reg_write(UC_X86_REG_EBX, 0)
        # Full job arrays, including indices 256/512/768, with guards.
        for i in range(SLOTS):
            record = bytes((1, i % 128, (i // 128) % 128, 0, 0, 0, 0, 0))
            u.mem_write(t["jobs"] + 8 + i * 8, record)
        u.emu_start(0x490057, 0x4900c5, count=5_000_000)
        self.assertEqual(u.reg_read(UC_X86_REG_EIP), 0x4900c5)
        self.assertEqual(self.get(u, 0x245bff4), SLOTS)
        self.assertEqual(bytes(u.mem_read(t["queue"], SLOTS * 8)),
                         bytes(u.mem_read(t["jobs"] + 8, SLOTS * 8)))
        self.assertEqual(self.get(u, t["jobs"]), 0)
        calls = []
        def native(u, address, size, context):
            if address == 0x496e8e:
                calls.append((u.reg_read(UC_X86_REG_EAX), u.reg_read(UC_X86_REG_ECX)))
                u.reg_write(UC_X86_REG_EAX, 0)
                self.native_return(u)
            elif address == 0x4906fd:
                self.native_return(u)
        u.hook_add(UC_HOOK_CODE, native)
        self.run_code(u, 0x48ff98, 0x4901a4)
        self.assertEqual(len(calls), SLOTS)
        self.assertEqual(self.get(u, 0x245bff4), 0)
        self.assertTrue(all(u.mem_read(t["queue"]+i*8, 1)[0] == 0 for i in range(SLOTS)))

    def test_fixture_job_state_commits_only_after_successful_consumption(self):
        t = self.report["terrain"]
        x, y = 12, 34
        index = x * 128 + y

        # The selector-owned map must remain clear until the native queue
        # consumer has actually attempted this tile. A failed attempt leaves
        # it clear so a later selector pass can enqueue it again.
        for retry, expected in ((1, 0), (0, 1)):
            u = self.machine()
            u.mem_write(t["queue"], bytes((1, x, y, 0, 0, 0, 0, 0)))
            self.put(u, t["fixture_retry"], retry)
            self.put(u, 0x245bff4, 10)
            u.reg_write(UC_X86_REG_ESI, t["queue"] + 1)
            u.reg_write(UC_X86_REG_EAX, 0x12345678)
            u.reg_write(UC_X86_REG_EDX, 0x87654321)
            self.run_code(u, 0x48ffdc, 0x48ffe7)
            self.assertEqual(u.mem_read(t["fixture_map"] + index, 1)[0], expected)
            self.assertEqual(u.mem_read(t["queue"], 1)[0], 0)
            self.assertEqual(u.reg_read(UC_X86_REG_EAX), 0x12345678)
            self.assertEqual(u.reg_read(UC_X86_REG_EDX), 0x87654321)

        # A partial retry skips fixture definitions that already own an
        # instance. Any constructor failure, including the separate class-1
        # tree pool, raises the retry latch at the common allocation return and
        # releases the model reference acquired before allocation.
        u = self.machine()
        definition = 0x3200800
        frame = STACK + 0x1000
        self.put(u, definition + 4, 0x1234)
        u.reg_write(UC_X86_REG_ESI, definition)
        u.reg_write(UC_X86_REG_EBP, frame)
        u.reg_write(UC_X86_REG_EAX, 0x55)
        self.run_code(u, 0x496eeb, 0x497009)
        self.assertEqual(u.reg_read(UC_X86_REG_EAX), 0x55)

        released = []
        def release(u, address, size, context):
            if address == 0x494ce4:
                sp = u.reg_read(UC_X86_REG_ESP)
                released.append(self.get(u, sp + 4))
                self.native_return(u)
        u.hook_add(UC_HOOK_CODE, release)
        self.put(u, definition + 4, 0xaaaaaaaa)
        u.reg_write(UC_X86_REG_ESI, definition)
        u.reg_write(UC_X86_REG_EBX, 74)
        u.reg_write(UC_X86_REG_EDI, 0)
        u.reg_write(UC_X86_REG_EAX, 0)
        self.run_code(u, 0x496fee, 0x497001)
        self.assertEqual(self.get(u, t["fixture_retry"]), 1)
        self.assertEqual(self.get(u, definition + 4), 0)
        self.assertEqual(released, [74])

        u = self.machine()
        self.put(u, t["fixture_retry"], 0)
        u.reg_write(UC_X86_REG_ESI, definition)
        u.reg_write(UC_X86_REG_EDI, 0)
        u.reg_write(UC_X86_REG_EAX, 1234)
        self.run_code(u, 0x496fee, 0x496ff5)
        self.assertEqual(self.get(u, t["fixture_retry"]), 0)
        self.assertEqual(self.get(u, definition + 4), 1234)

    def test_word_ids_and_allocator_full_boundary(self):
        u = self.machine()
        t = self.report["terrain"]
        for slot in (1, 255, 256, 512, SLOTS - 1):
            u.reg_write(UC_X86_REG_EAX, 64 * 128 + 62)
            u.reg_write(UC_X86_REG_ECX, slot)
            self.run_code(u, 0x57bebf, 0x57bec5)
            u.reg_write(UC_X86_REG_EAX, 64)
            u.reg_write(UC_X86_REG_EDX, 62)
            u.reg_write(UC_X86_REG_ESP, STACK)
            self.run_code(u, 0x5800a8)
            self.assertEqual(u.reg_read(UC_X86_REG_EAX), slot)
        for slot in range(1, SLOTS - 1):
            self.put(u, t["records"] + slot * 24, 1)
        u.reg_write(UC_X86_REG_ESP, STACK)
        self.run_code(u, 0x5800cc)
        self.assertEqual(u.reg_read(UC_X86_REG_EAX), SLOTS - 1)
        self.put(u, t["records"] + (SLOTS - 1) * 24, 1)
        u.reg_write(UC_X86_REG_ESP, STACK)
        self.run_code(u, 0x5800cc)
        self.assertEqual(u.reg_read(UC_X86_REG_EAX), 0)

    def test_capital_region_reset_keeps_native_object_cleanup_bound(self):
        u = self.machine()
        t = self.report["terrain"]
        self.put(u, 0x1495824, 1)  # Terrain-object mode at 0x5819cf.

        # This reproduces the crash registers: the first extended entries can
        # be active while their object pool contains a state sentinel. The
        # native reset loop deliberately stops before slot 50.
        self.put(u, t["records"] + 53 * 24, 1)
        self.put(u, t["pools"][0x2456e98] + 53 * 4, 2)
        u.reg_write(UC_X86_REG_ESP, STACK)
        self.run_code(u, 0x57d32e, 0x57d340)
        self.assertEqual(u.reg_read(UC_X86_REG_ESI), 50)

    def test_region_shutdown_rejects_inactive_invalid_or_out_of_range_slots(self):
        u = self.machine()
        t = self.report["terrain"]
        slot = 512
        self.put(u, 0x1495824, 1)  # Terrain-object mode at 0x5819cf.

        def run_slot(index):
            u.reg_write(UC_X86_REG_ESP, STACK)
            self.put(u, STACK, STOP)
            u.reg_write(UC_X86_REG_ECX, index)
            self.run_code(u, 0x5819cf)

        self.put(u, t["pools"][0x2456e98] + slot * 4, 2)  # Poison stale pointer.
        run_slot(slot)

        # A live record can also contain a small non-pointer state sentinel.
        self.put(u, t["records"] + slot * 24, 1)
        run_slot(slot)

        # The same slot is allowed through when it has a real terrain object.
        terrain_object = 0x3200800
        self.put(u, t["pools"][0x2456e98] + slot * 4, terrain_object)
        self.put(u, terrain_object + 0xc0, 0)
        calls = []

        def native(u, address, size, context):
            if address == 0x655f50:
                calls.append(u.reg_read(UC_X86_REG_ECX))
                self.native_return(u, 8)
        u.hook_add(UC_HOOK_CODE, native)
        run_slot(slot)
        self.assertEqual(calls, [terrain_object])

        # An invalid index must not read beyond the expanded pointer array.
        run_slot(SLOTS)

    def test_selector_load_move_teleport_edges_and_legacy(self):
        u = self.machine()
        t = self.report["terrain"]
        nodes = 0x3300000
        u.mem_map(nodes, 0x40000)
        for slot in range(SLOTS):
            for base in (0x2456dd0, 0x2457e50, 0x2456d08):
                self.put(u, t["pools"][base] + slot * 4, nodes + slot * 256)
        u.mem_write(0xac9b28, struct.pack("<I", 1) * (128 * 128))
        u.mem_write(0xac1b28, b"\xff\xff" * (128 * 128))
        native_calls = {0x57dc2f, 0x57dd0e, 0x57de5a, 0x57dd68, 0x655f50}
        loaded = []
        released = []
        destroyed = []

        def native(u, address, size, context):
            if address == 0x57be63:
                sp = u.reg_read(UC_X86_REG_ESP)
                x, y = self.get(u, sp + 4), self.get(u, sp + 8)
                slot = next((i for i in range(1, SLOTS)
                             if not self.get(u, t["records"] + i * 24)), 0)
                self.assertNotEqual(slot, 0, "Residency overflow")
                u.mem_write(t["records"] + slot * 24, struct.pack("<6I", 1, 0, x, y, 0, 0))
                u.mem_write(t["map"] + (x * 128 + y) * 2, struct.pack("<H", slot))
                loaded.append((x, y, slot))
                u.reg_write(UC_X86_REG_EAX, slot)
                self.native_return(u)
            elif address in native_calls:
                if address == 0x57dc2f:
                    destroyed.append(u.reg_read(UC_X86_REG_EAX))
                if address == 0x57de5a:
                    released.append(u.reg_read(UC_X86_REG_ESI))
                u.reg_write(UC_X86_REG_EAX, 0)
                self.native_return(u, 8 if address == 0x655f50 else 0)

        u.hook_add(UC_HOOK_CODE, native)

        previous_fixtures = set()
        def select(x, y, cap):
            nonlocal previous_fixtures
            loaded.clear()
            released.clear()
            destroyed.clear()
            self.put(u, DISTANCE, cap)
            u.mem_write(t["jobs"], bytes(8 + SLOTS * 16))
            # Enter after the original float-to-tile conversion. Execute the
            # entire native selector, cleanup and job emission from here.
            frame = STACK + 0x1000
            for offset, value in ((0, 0), (4, STOP), (0x10, t["jobs"]),
                                  (-0x10, x), (-0x1c, 0), (-0x20, 0), (-0x24, 0)):
                self.put(u, frame + offset, value)
            u.reg_write(UC_X86_REG_EBP, frame)
            u.reg_write(UC_X86_REG_ESP, frame - 0x24)
            u.reg_write(UC_X86_REG_EAX, y)
            u.emu_start(0x57d95c, STOP, count=2_000_000)
            self.assertEqual(u.reg_read(UC_X86_REG_EIP), STOP)
            radius = {100000: 13, 50000: 7}.get(cap, 2)
            expected = {(a, b) for a in range(max(x-radius, 0), min(x+radius, 127)+1)
                        for b in range(max(y-radius, 0), min(y+radius, 127)+1)}
            for a, b in expected:
                slot = struct.unpack("<H", u.mem_read(t["map"] + (a*128+b)*2, 2))[0]
                if not slot and max(abs(a-x), abs(b-y)) > 2:
                    continue
                self.assertTrue(0 < slot < SLOTS)
                self.assertEqual((self.get(u, t["records"] + slot*24+8),
                                  self.get(u, t["records"] + slot*24+12)), (a, b))
            fixture_radius = {100000: RADIUS, 50000: 7}.get(cap, 2)
            fixture_expected = {(a, b)
                                for a in range(max(x-fixture_radius, 0), min(x+fixture_radius, 127)+1)
                                for b in range(max(y-fixture_radius, 0), min(y+fixture_radius, 127)+1)}
            wanted_fixtures = {(index // 128, index % 128)
                               for index in range(128 * 128)
                               if u.mem_read(t['fixture_map'] + index, 1)[0]}
            removed = previous_fixtures - wanted_fixtures
            addition_count = self.get(u, t["jobs"])
            addition_jobs = set()
            addition_rings = []
            for i in range(addition_count):
                flag, a, b = u.mem_read(t["jobs"] + 8 + i * 8, 3)
                self.assertEqual(flag, 1)
                addition_jobs.add((a, b))
                addition_rings.append(max(abs(a-x), abs(b-y)))
            self.assertEqual(len(addition_jobs), addition_count)
            self.assertTrue(addition_jobs.isdisjoint(wanted_fixtures),
                            "Fixture residency committed before queue consumption")
            self.assertEqual(self.get(u, t["jobs"]+4), len(removed))
            self.assertLessEqual(len(addition_jobs), FIXTURE_BATCH)
            # Cleanup is deliberately not batched: it must run while the old
            # cell's fixture-definition list is still valid.
            for offset, expected_jobs in ((8+SLOTS*8, removed),):
                actual = set()
                job_rings = []
                for i in range(len(expected_jobs)):
                    flag, a, b = u.mem_read(t["jobs"]+offset+i*8, 3)
                    self.assertEqual(flag, 1)
                    actual.add((a,b))
                    job_rings.append(max(abs(a-x),abs(b-y)))
                self.assertEqual(actual, expected_jobs)
                self.assertEqual(u.mem_read(t["jobs"]+offset+len(expected_jobs)*8, 1)[0], 0)
            self.assertEqual(addition_rings, sorted(addition_rings))
            # Model successful native queue consumption for subsequent
            # selector slices. The dedicated consumer test above verifies the
            # actual commit and retry hook independently.
            for a, b in addition_jobs:
                u.mem_write(t["fixture_map"] + a * 128 + b, b"\x01")
            wanted_fixtures.update(addition_jobs)
            previous_fixtures = wanted_fixtures
            self.assertTrue(addition_jobs.issubset(fixture_expected))
            if self.get(u, t["terrain_pending"]):
                self.assertTrue(all(max(abs(a-x), abs(b-y)) <= 2 for a, b in addition_jobs),
                                "Distant fixture work delayed terrain streaming")
            newly_loaded = {s for _, _, s in loaded}
            for a, b in expected:
                slot = struct.unpack("<H", u.mem_read(t["map"] + (a*128+b)*2, 2))[0]
                if not slot:
                    continue
                if slot not in newly_loaded and max(abs(a-x), abs(b-y)) >= 2:
                    self.assertIn(slot, released, "Distant tile kept a near-detail slot")
            # Every nonzero map entry must still point to its owning record.
            for index, (slot,) in enumerate(struct.iter_unpack("<H", bytes(u.mem_read(t["map"], 32768)))):
                if slot:
                    self.assertEqual(self.get(u, t["records"]+slot*24), 1)
                    self.assertEqual((self.get(u, t["records"]+slot*24+8),
                                      self.get(u, t["records"]+slot*24+12)), divmod(index, 128))
            rings = [max(abs(a-x),abs(b-y)) for a,b,_ in loaded]
            self.assertEqual(rings, sorted(rings), "Distant terrain loaded before nearby terrain")
            self.assertLessEqual(sum(r>2 for r in rings), TERRAIN_BATCH)
            ready = self.get(u, self.report["symbols"]["terrain_view"])
            if cap >= 50000:
                for a,b in expected:
                    slot = struct.unpack("<H", u.mem_read(t["map"]+(a*128+b)*2,2))[0]
                    if not slot:
                        safe = (max(abs(a-x),abs(b-y))-1)*8192-1024
                        self.assertLessEqual(ready, safe, "Visible horizon reaches an unloaded tile")
            return len(loaded)

        def prime(x, y, cap, missing=()):
            nonlocal previous_fixtures
            radius = {100000: 13, 50000: 7}.get(cap, 2)
            wanted = {(a, b)
                      for a in range(max(x-radius, 0), min(x+radius, 127)+1)
                      for b in range(max(y-radius, 0), min(y+radius, 127)+1)}
            missing = set(missing)
            resident = wanted - missing
            u.mem_write(t["records"], bytes(SLOTS * 24))
            u.mem_write(t["map"], bytes(128 * 128 * 2))
            u.mem_write(t["fixture_map"], bytes(128 * 128))
            for slot, (a, b) in enumerate(sorted(resident), 1):
                u.mem_write(t["records"] + slot * 24,
                            struct.pack("<6I", 1, 0, a, b, 0, 0))
                u.mem_write(t["map"] + (a * 128 + b) * 2,
                            struct.pack("<H", slot))
                u.mem_write(t["fixture_map"] + a * 128 + b, b"\x01")
            previous_fixtures = resident

        # A cold load preserves the native 5x5 safety window, then admits a
        # tightly bounded terrain slice. Until terrain catches up, only the
        # native nearby fixture window may enqueue work on the shared path.
        self.assertEqual(select(64, 64, 100000), 25 + TERRAIN_BATCH)
        self.assertEqual(self.get(u, t["stream_pending"]), 1)
        self.assertEqual(self.get(u, t["terrain_pending"]), 1)
        self.assertEqual(select(64, 64, 100000), TERRAIN_BATCH)
        self.assertEqual(self.get(u, t["stream_pending"]), 1)

        # Near-complete states converge and drop back to the idle timer without
        # emulating hundreds of otherwise identical intermediate frames.
        missing = {(51, 51), (51, 77), (77, 51), (77, 77)}
        prime(64, 64, 100000, missing)
        self.assertEqual(select(64, 64, 100000), TERRAIN_BATCH)
        self.assertEqual(self.get(u, t["stream_pending"]), 1)
        self.assertEqual(select(64, 64, 100000), TERRAIN_BATCH)
        self.assertEqual(self.get(u, t["terrain_pending"]), 0)
        # Distant fixtures start only after terrain is complete and retain
        # their independent one-job slice budget.
        for _ in range(len(missing) - 1):
            self.assertEqual(select(64, 64, 100000), 0)
        self.assertEqual(self.get(u, t["stream_pending"]), 0)

        # Region transitions must finish native teardown synchronously. Leaving
        # stale records for later slices lets a capital unload invalidate their
        # scene pointers before the region-shutdown traversal reaches them.
        prime(64, 64, 100000)
        self.assertEqual(select(0, 0, 100000), 9 + TERRAIN_BATCH)
        self.assertEqual(len(destroyed), 27 * 27)
        for a in range(51, 78):
            for b in range(51, 78):
                self.assertEqual(u.mem_read(t["map"] + (a * 128 + b) * 2, 2),
                                 b"\0\0")
        self.assertEqual(self.get(u, t["stream_pending"]), 1)

        # Exercise edge clipping, the smaller extended radius, and returning to
        # a legacy radius without requiring a long convergence loop.
        prime(127, 127, 100000, {(114, 114)})
        self.assertEqual(select(127, 127, 100000), 1)
        prime(64, 64, 50000, {(57, 57), (57, 71), (71, 57)})
        self.assertEqual(select(64, 64, 50000), TERRAIN_BATCH)
        self.assertEqual(self.get(u, t["terrain_pending"]), 1)
        prime(64, 64, 100000)
        self.assertEqual(select(64, 64, 20000), 0)
        self.assertGreater(len(destroyed), 0)
        self.assertEqual(self.get(u, t["stream_pending"]), 0)

    def test_all_expanded_array_lifetimes(self):
        # Execute every rewritten constructor/destructor argument thunk to
        # confirm the native helper sees the expanded count and correct base.
        for base, stride in POOLS.items():
            pool = self.report["terrain"]["pools"][base]
            matches = [c for c in self.report["changes"]
                       if 0x798000 <= int(c["va"], 16) < 0x79c000
                       and c["before"].startswith("6a326a0468")
                       and c["before"].endswith(struct.pack("<I", base).hex())]
            if stride == 4:
                self.assertEqual(len(matches), 2)
            for change in matches:
                u = self.machine()
                va = int(change["va"], 16)
                self.run_code(u, va, va + 9)
                sp = u.reg_read(UC_X86_REG_ESP)
                self.assertEqual(tuple(self.get(u, sp+i) for i in (0,4,8)), (pool, 4, SLOTS))


if __name__ == "__main__":
    unittest.main(verbosity=2)
