"""Create a synthetic, import-free PE for suspended-process tests (no game code).

Match the client's image reservation size so Wine's initial allocations exercise
the boundary immediately before the fixed tooltip payload. Never resume this PE.
"""
from pathlib import Path
import struct
import sys


def build():
    hooks = {
        0x4d3eed: "b84e107900", 0x4d7784: "b881557900",
        0x4d4483: "b8062b7900", 0x4d420d: "e8eb640400",
        0x4d4262: "568b359cc6f600", 0x4d42c4: "5657bfb0283102",
        0x410c96: "8bf3e8c9611a00", 0x410baa: "8bf3e8207f0100",
    }
    raw_size = 0xe0000
    image = bytearray(0x200 + raw_size)
    image[:2] = b"MZ"
    struct.pack_into("<I", image, 0x3c, 0x80)
    image[0x80:0x84] = b"PE\0\0"
    struct.pack_into("<HHIIIHH", image, 0x84, 0x14c, 1, 0, 0, 0, 224, 0x103)
    opt = 0x98
    struct.pack_into("<H", image, opt, 0x10b)
    struct.pack_into("<III", image, opt + 16, 0x1000, 0x1000, 0x1000)
    struct.pack_into("<III", image, opt + 28, 0x400000, 0x1000, 0x200)
    struct.pack_into("<HH", image, opt + 40, 4, 0)
    struct.pack_into("<HH", image, opt + 48, 4, 0)
    struct.pack_into("<II", image, opt + 56, 0x207e000, 0x200)
    struct.pack_into("<H", image, opt + 68, 3)
    struct.pack_into("<IIIIII", image, opt + 72, 0x100000, 0x1000,
                     0x100000, 0x1000, 0, 16)
    struct.pack_into("<8sIIIIIIHHI", image, opt + 224, b".text", 0x207d000,
                     0x1000, raw_size, 0x200, 0, 0, 0, 0, 0x60000020)
    image[0x200] = 0xc3
    for address, hex_bytes in hooks.items():
        offset = address - 0x401000 + 0x200
        image[offset:offset + len(hex_bytes) // 2] = bytes.fromhex(hex_bytes)
    return image


if __name__ == "__main__":
    Path(sys.argv[1]).write_bytes(build())
