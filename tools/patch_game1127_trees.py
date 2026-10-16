"""Relocate the audited 1.127 class-1 tree/vegetation instance pool."""
import struct


TREE_SLOTS = 32768
OLD_BASE = 0x22FD2F0
OLD_END = OLD_BASE + 5000 * 16


def extend_trees(allocate, replace):
    base = allocate("tree_instances", TREE_SLOTS * 16)

    # Only these instructions address the 5,000-entry class-1 instance array.
    # The identical values at 0x4a5668/0x4a571f/0x4a575a are the end of the
    # preceding model-name array, while 0x2310b70 is also the base of the
    # following 128-entry tree-template array. Those adjacent-array references
    # must remain untouched.
    sites = (
        (0x4A0664, "8b80f0d22f02", 2, OLD_BASE),
        (0x4A5ECA, "b900d32f02", 1, OLD_BASE + 16),
        (0x4A5ED8, "81f9700b3102", 2, OLD_END),
        (0x4A670D, "81c7f0d22f02", 2, OLD_BASE),
        (0x4A6D3D, "8d88f0d22f02", 2, OLD_BASE),
        (0x4A6D48, "8b80f8d22f02", 2, OLD_BASE + 8),
        (0x4A6E5D, "bef0d22f02", 1, OLD_BASE),
        (0x4A6E9C, "81fe700b3102", 2, OLD_END),
        (0x4A6F0F, "bbf0d22f02", 1, OLD_BASE),
        (0x4A6FEA, "81fb700b3102", 2, OLD_END),
        (0x797A0A, "6888130000", 1, 5000),
        (0x797A11, "68f0d22f02", 1, OLD_BASE),
        (0x79AC34, "6888130000", 1, 5000),
        (0x79AC3B, "68f0d22f02", 1, OLD_BASE),
    )
    for va, before_hex, operand_offset, old in sites:
        before = bytes.fromhex(before_hex)
        after = bytearray(before)
        if old == 5000:
            value = TREE_SLOTS
        elif old == OLD_END:
            value = base + TREE_SLOTS * 16
        else:
            assert OLD_BASE <= old < OLD_END
            value = base + old - OLD_BASE
        struct.pack_into("<I", after, operand_offset, value)
        replace(va, before, bytes(after))
    return {"base": base, "slots": TREE_SLOTS}
