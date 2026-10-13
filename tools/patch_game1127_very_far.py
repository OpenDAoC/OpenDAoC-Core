#!/usr/bin/env python3
"""Build a separate DAoC 1.127 client with a fourth terrain clip choice.

Requires pefile and keystone-engine. Never edits the input or a running process.
Only the exact inspected Blackthorn client is accepted. See the companion MD.
"""
from __future__ import annotations

import argparse
import hashlib
from pathlib import Path
import struct

import pefile
from keystone import Ks, KS_ARCH_X86, KS_MODE_32
from patch_game1127_terrain import extend

EXPECTED_SHA256 = "3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833"
BASE = 0x400000
SECTION = b".btclip\0"
MARKER = b"BTCLIP1\0"
DISTANCE = 0x999018
FAR = 20_000
VERY_FAR = 50_000
EXTREME = 100_000
ENVIRONMENT_MULTIPLIER = VERY_FAR // FAR


def align(value: int, alignment: int) -> int:
    return (value + alignment - 1) // alignment * alignment


def build(original: bytes, *, runtime_code: int | None = None,
          runtime_data: int | None = None) -> tuple[bytes, dict]:
    digest = hashlib.sha256(original).hexdigest()
    if digest != EXPECTED_SHA256:
        raise ValueError(f"Unsupported input SHA-256: {digest}; no output written")
    pe = pefile.PE(data=original)
    if pe.OPTIONAL_HEADER.ImageBase != BASE or pe.FILE_HEADER.Machine != 0x14c:
        raise ValueError("Expected the fixed-base x86 client")
    if pe.OPTIONAL_HEADER.DATA_DIRECTORY[5].Size:
        raise ValueError("Unexpected relocation table")
    header = pe.sections[-1].get_file_offset() + 40
    if header + 80 > pe.OPTIONAL_HEADER.SizeOfHeaders or any(original[header:header + 80]):
        raise ValueError("No room for code and terrain data section headers")
    if pe.get_overlay_data_start_offset() is not None:
        raise ValueError("Unexpected file overlay")
    section_rva = align(max(s.VirtualAddress + max(s.Misc_VirtualSize, s.SizeOfRawData)
                            for s in pe.sections), pe.OPTIONAL_HEADER.SectionAlignment)
    section_va = BASE + section_rva
    if runtime_code is not None:
        section_va = runtime_code
    blob = bytearray(MARKER)
    symbols: dict[str, int] = {}
    terrain_rva = section_rva + 0x10000
    terrain_blob = bytearray()
    code_ranges = []
    data_ranges = []

    def allocate(name: str, size: int) -> int:
        terrain_blob.extend(bytes(align(len(terrain_blob), 16) - len(terrain_blob)))
        address = (runtime_data if runtime_data is not None else BASE + terrain_rva) + len(terrain_blob)
        terrain_blob.extend(bytes(size))
        symbols[name] = address
        return address

    def data(name: str, value: bytes) -> int:
        blob.extend(bytes(align(len(blob), 16) - len(blob)))
        symbols[name] = section_va + len(blob)
        blob.extend(value)
        data_ranges.append((symbols[name] - section_va, len(value)))
        return symbols[name]

    def code(name: str, assembly: str) -> int:
        address = section_va + align(len(blob), 16)
        encoded, _ = Ks(KS_ARCH_X86, KS_MODE_32).asm(assembly, addr=address)
        result = data(name, bytes(encoded))
        data_ranges.pop()
        code_ranges.append((result - section_va, len(encoded)))
        return result

    def read(va: int, size: int) -> bytes:
        return pe.get_data(va - BASE, size)

    terrain_view = allocate("terrain_view", 8)  # Ready distance / eased distance.

    label = data("label", b"Very Far\0")
    full_label = data("full_label", b"Clip Plane: Very Far\0")
    extreme_label = data("extreme_label", b"Extreme\0")
    extreme_full_label = data("extreme_full_label", b"Clip Plane: Extreme\0")
    # Legacy config ordering is Far, Medium, Near; retain persisted values 0..2.
    table = data("config_table", read(0x997200, 48) +
                 struct.pack("<4I", full_label, 3, 0, 0) +
                 struct.pack("<4I", extreme_full_label, 4, 0, 0) + bytes(16))
    setter = code("setter", f"""
        cmp eax, 3
        jne extreme_setter
        mov dword ptr [{DISTANCE}], {VERY_FAR}
        ret
    extreme_setter:
        cmp eax, 4
        jne old_setter
        mov dword ptr [{DISTANCE}], {EXTREME}
        ret
    old_setter:
        sub eax, 0
        jz 0x4516d7
        jmp 0x4516bb
    """)
    getter = code("getter", f"""
        mov eax, dword ptr [{DISTANCE}]
        cmp eax, {VERY_FAR}
        jne extreme_getter
        mov eax, 3
        ret
    extreme_getter:
        cmp eax, {EXTREME}
        jne 0x4516e7
        mov eax, 4
        ret
    """)
    # The original call consumes one label argument. Append the new label only
    # at the terrain combo's Far call; the figure clip combo is left alone.
    menu = code("menu", f"""
        call 0x50cc6f
        push {label}
        mov eax, dword ptr [esi + 0xd4]
        call 0x50cc6f
        push {extreme_label}
        mov eax, dword ptr [esi + 0xd4]
        call 0x50cc6f
        jmp 0x534fa4
    """)
    # Original save code uses 2 - index. New index 3 must persist as 3, not -1.
    save = code("save", """
        cmp eax, 3
        jb old_save
        cmp eax, 4
        ja old_save
        mov ecx, eax
        jmp 0x4519f8
    old_save:
        push 2
        pop ecx
        sub ecx, eax
        jmp 0x4519f8
    """)
    # Append a fourth string to the login options vector. Reuse the same local
    # string and EH cleanup state as the preceding Near entry, then replay LEA.
    pregame_append = lambda text: f"""
        push {text}
        lea ecx, [ebp - 0x28]
        call 0x4043e5
        lea eax, [ebp - 0x28]
        push eax
        mov eax, esi
        mov dword ptr [ebp - 4], 0x12
        call 0x426e3f
        or dword ptr [ebp - 4], -1
        push edi
        push 1
        lea ecx, [ebp - 0x28]
        call 0x40510c
    """
    pregame = code("pregame", pregame_append(label) + pregame_append(extreme_label) + """
        lea esi, [ebx + 0x184]
        jmp 0x55e811
    """)
    # Outdoor region/area/weather fog can be shorter than the user's cap.
    # Extended modes use loaded coverage capped to their selected distance.
    # Preserve invalid-region, dungeon, underwater and non-positive ranges.
    environment = code("environment", f"""
        push ecx
        cmp dword ptr [{DISTANCE}], {VERY_FAR}
        je extended
        cmp dword ptr [{DISTANCE}], {EXTREME}
        jne done
    extended:
        cmp edi, -1
        je done
        cmp dword ptr [ebp - 0x14], 0
        jne done
        mov ecx, edi
        imul ecx, ecx, 0x4a8
        cmp dword ptr [ecx + 0xabbe10], 2
        je done
        mov eax, dword ptr [ebp - 8]
        test eax, eax
        jle done
        mov eax, dword ptr [{terrain_view}]
        test eax, eax
        jg have_ready_distance
        mov eax, {FAR}
    have_ready_distance:
        cmp eax, dword ptr [{DISTANCE}]
        jle within_cap
        mov eax, dword ptr [{DISTANCE}]
    within_cap:
        mov ecx, dword ptr [{terrain_view+4}]
        test ecx, ecx
        jle store_distance
        cmp eax, ecx
        jle store_distance
        add ecx, 256
        cmp eax, ecx
        jle store_distance
        mov eax, ecx
    store_distance:
        mov dword ptr [{terrain_view+4}], eax
        mov dword ptr [ebp - 8], eax
    done:
        pop ecx
        cmp edi, -1
        mov eax, dword ptr [{DISTANCE}]
        jmp 0x48e50d
    """)

    patched = bytearray(original)
    changes = []

    def replace(va: int, expected: bytes, replacement: bytes):
        if read(va, len(expected)) != expected or len(expected) != len(replacement):
            raise ValueError(f"Patch-site mismatch at {va:#x}")
        offset = pe.get_offset_from_rva(va - BASE)
        patched[offset:offset + len(expected)] = replacement
        changes.append({"va": hex(va), "before": expected.hex(), "after": replacement.hex()})

    def jump(va: int, expected_hex: str, target: int):
        expected = bytes.fromhex(expected_hex)
        replacement = b"\xe9" + struct.pack("<i", target - va - 5)
        replace(va, expected, replacement + b"\x90" * (len(expected) - 5))

    jump(0x4516b6, "83e800741c", setter)
    jump(0x4516e2, "a118909900", getter)
    jump(0x534f9f, "e8cb7cfdff", menu)
    jump(0x4519f3, "6a02592bc8", save)
    jump(0x55e80b, "8db384010000", pregame)
    jump(0x48e505, "83ffffa118909900", environment)
    replace(0x997444, struct.pack("<I", 0x997200), struct.pack("<I", table))
    terrain = extend(read, code, jump, replace, allocate, data, terrain_view)
    if runtime_code is not None:
        assert runtime_data is not None
        return b"", {"code": bytes(blob), "data_size": len(terrain_blob),
                     "code_ranges": code_ranges, "data_ranges": data_ranges,
                     "changes": changes, "symbols": symbols, "terrain": terrain}
    if len(blob) > 0x10000:
        raise ValueError("Terrain hooks exceed reserved code space")

    raw_offset = align(len(patched), pe.OPTIONAL_HEADER.FileAlignment)
    raw_size = align(len(blob), pe.OPTIONAL_HEADER.FileAlignment)
    patched.extend(bytes(raw_offset - len(patched)))
    patched.extend(blob)
    patched.extend(bytes(raw_size - len(blob)))
    # Read/execute, not writable: the new section only contains immutable code/data.
    patched[header:header + 40] = struct.pack(
        "<8sIIIIIIHHI", SECTION, terrain_rva - section_rva, section_rva, raw_size, raw_offset,
        0, 0, 0, 0, 0x60000020)
    terrain_raw_offset = len(patched)
    terrain_raw_size = align(len(terrain_blob), pe.OPTIONAL_HEADER.FileAlignment)
    patched.extend(terrain_blob)
    patched.extend(bytes(terrain_raw_size - len(terrain_blob)))
    patched[header + 40:header + 80] = struct.pack(
        "<8sIIIIIIHHI", b".btterr\0", len(terrain_blob), terrain_rva,
        terrain_raw_size, terrain_raw_offset, 0, 0, 0, 0, 0xc0000040)
    struct.pack_into("<H", patched, pe.FILE_HEADER.get_field_absolute_offset("NumberOfSections"),
                     len(pe.sections) + 2)
    struct.pack_into("<I", patched, pe.OPTIONAL_HEADER.get_field_absolute_offset("SizeOfImage"),
                     align(terrain_rva + len(terrain_blob), pe.OPTIONAL_HEADER.SectionAlignment))
    struct.pack_into("<I", patched, pe.OPTIONAL_HEADER.get_field_absolute_offset("SizeOfInitializedData"),
                     pe.OPTIONAL_HEADER.SizeOfInitializedData + terrain_raw_size)
    struct.pack_into("<I", patched, pe.OPTIONAL_HEADER.get_field_absolute_offset("SizeOfCode"),
                     pe.OPTIONAL_HEADER.SizeOfCode + raw_size)
    struct.pack_into("<I", patched, pe.OPTIONAL_HEADER.get_field_absolute_offset("CheckSum"), 0)
    check = pefile.PE(data=bytes(patched))
    struct.pack_into("<I", patched, check.OPTIONAL_HEADER.get_field_absolute_offset("CheckSum"),
                     check.generate_checksum())
    return bytes(patched), {"input_sha256": digest, "output_sha256": hashlib.sha256(patched).hexdigest(),
                            "symbols": symbols, "changes": changes,
                            "section_va": section_va, "section_size": len(blob), "terrain": terrain}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if args.input.resolve() == args.output.resolve():
        parser.error("Input and output must be different; keep the original as a backup")
    output, report = build(args.input.read_bytes())
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("xb") as stream:
        stream.write(output)
    if args.output.read_bytes() != output:
        raise RuntimeError("Output verification failed")
    print(f"Built: {args.output}\nSHA-256: {report['output_sha256']}")
    print(f"Terrain: Near 8000, Medium 12000, Far {FAR}, Very Far {VERY_FAR}, Extreme {EXTREME}")


if __name__ == "__main__":
    main()
