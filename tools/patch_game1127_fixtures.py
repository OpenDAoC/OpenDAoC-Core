"""Relocate the audited 1.127 fixture-instance pool (not the model cache)."""
import json
from pathlib import Path
import struct

FIXTURE_SLOTS = 32768
OLD_BASE = 0x1feafb8
OLD_END = OLD_BASE + 5000 * 20


def extend_fixtures(allocate, replace):
    # Extra sentinel keeps the native inclusive getter safe at slot == count.
    base = allocate("fixture_instances", (FIXTURE_SLOTS + 1) * 20)
    sites = json.loads(Path(__file__).with_name("patch_game1127_fixture_sites.json").read_text())
    for site in sites:
        va, old = site["va"], site["value"]
        if old == 5000:
            value = FIXTURE_SLOTS
        elif va in (0x477966, 0x478345, 0x478a7b):
            # Scans hold pointers to a field, so their sentinel lies beyond
            # the array base's end. Same address elsewhere is the model cache.
            value = base + FIXTURE_SLOTS * 20 + old - OLD_END
        else:
            assert OLD_BASE <= old < OLD_END
            value = base + old - OLD_BASE
        before = bytes.fromhex(site["before"])
        after = bytearray(before)
        struct.pack_into("<I", after, site["operand_offset"], value)
        replace(va, before, bytes(after))
    return {"base": base, "slots": FIXTURE_SLOTS}
