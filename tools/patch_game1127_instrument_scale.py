#!/usr/bin/env python3
"""Build a separate DAoC 1.127 client with slot-independent instrument scale.

The original client initializes held-object scale to 0.9 and changes it to
1.0 only for the active weapon-slot path. Instruments use the same object
models in the two-handed and distance slots, so their visible size changes
with the active slot. This patch keeps the original slot and active-mask
protocol intact and selects 1.0 for the packed instrument object-table
signature (Stance=0, Hand=1).

Requires pefile and keystone-engine. Never edits the input DLL.
Only the exact inspected Blackthorn 1.127 client is accepted.
"""
from __future__ import annotations

import argparse
import hashlib
from pathlib import Path
import struct

import pefile
from keystone import Ks, KS_ARCH_X86, KS_MODE_32


EXPECTED_SHA256 = "1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb"
BASE = 0x400000
SECTION = b".btinst\0"
MARKER = b"BTINST1\0"
OBJECT_TABLE = 0x106A7F0
OBJECT_RECORD_SIZE = 0xC4
EQUIPMENT_FLAGS_OFFSET = 16 * 2
INSTRUMENT_EQUIPMENT_FLAGS = 0x0100  # Hand=1 in the high byte, Stance=0.
SCALE_SLOT = 0x64
DEFAULT_SCALE = 0x3F666666  # 0.9f, unchanged for non-instruments.
INSTRUMENT_SCALE = 0x3F800000  # 1.0f.
SCALE_SITE = 0x422889
SCALE_CONTINUATION = 0x422890


def align(value: int, alignment: int) -> int:
    return (value + alignment - 1) // alignment * alignment


def build(original: bytes) -> tuple[bytes, dict]:
    digest = hashlib.sha256(original).hexdigest()
    if digest != EXPECTED_SHA256:
        raise ValueError(f"Unsupported input SHA-256: {digest}; no output written")

    pe = pefile.PE(data=original)
    if pe.OPTIONAL_HEADER.ImageBase != BASE or pe.FILE_HEADER.Machine != 0x14C:
        raise ValueError("Expected the fixed-base x86 client")
    if pe.OPTIONAL_HEADER.DATA_DIRECTORY[5].Size:
        raise ValueError("Unexpected relocation table")
    if pe.get_overlay_data_start_offset() is not None:
        raise ValueError("Unexpected file overlay")

    header = pe.sections[-1].get_file_offset() + 40
    if header + 40 > pe.OPTIONAL_HEADER.SizeOfHeaders:
        raise ValueError("No room for the instrument patch section header")
    if any(original[header:header + 40]):
        raise ValueError("Instrument patch section header area is not empty")

    section_rva = align(
        max(s.VirtualAddress + max(s.Misc_VirtualSize, s.SizeOfRawData)
            for s in pe.sections),
        pe.OPTIONAL_HEADER.SectionAlignment,
    )
    section_va = BASE + section_rva
    blob = bytearray(MARKER)
    symbols: dict[str, int] = {}
    code_ranges = []

    def code(name: str, assembly: str) -> int:
        offset = align(len(blob), 16)
        address = section_va + offset
        encoded, _ = Ks(KS_ARCH_X86, KS_MODE_32).asm(assembly, addr=address)
        blob.extend(bytes(offset - len(blob)))
        symbols[name] = address
        blob.extend(bytes(encoded))
        code_ranges.append((offset, len(encoded)))
        return address

    # EBX contains model_id * 0xc4 at this point in the native renderer.
    # The table is loaded at a fixed address by this non-relocatable client.
    instrument_scale = code(
        "instrument_scale",
        f"""
        mov dword ptr [ebp + {SCALE_SLOT:#x}], {DEFAULT_SCALE:#x}
        pushfd
        cmp word ptr [ebx + {OBJECT_TABLE + EQUIPMENT_FLAGS_OFFSET:#x}], {INSTRUMENT_EQUIPMENT_FLAGS:#x}
        jne not_instrument
        mov dword ptr [ebp + {SCALE_SLOT:#x}], {INSTRUMENT_SCALE:#x}
    not_instrument:
        popfd
        jmp {SCALE_CONTINUATION:#x}
        """,
    )

    patched = bytearray(original)
    changes = []

    def read(va: int, size: int) -> bytes:
        return pe.get_data(va - BASE, size)

    def replace(va: int, expected: bytes, replacement: bytes):
        if len(expected) != len(replacement) or read(va, len(expected)) != expected:
            raise ValueError(f"Patch-site mismatch at {va:#x}")
        offset = pe.get_offset_from_rva(va - BASE)
        patched[offset:offset + len(expected)] = replacement
        changes.append({"va": hex(va), "before": expected.hex(), "after": replacement.hex()})

    expected = bytes.fromhex("c745646666663f")
    replacement = b"\xe9" + struct.pack("<i", instrument_scale - SCALE_SITE - 5) + b"\x90\x90"
    replace(SCALE_SITE, expected, replacement)

    raw_offset = align(len(patched), pe.OPTIONAL_HEADER.FileAlignment)
    raw_size = align(len(blob), pe.OPTIONAL_HEADER.FileAlignment)
    patched.extend(bytes(raw_offset - len(patched)))
    patched.extend(blob)
    patched.extend(bytes(raw_size - len(blob)))

    patched[header:header + 40] = struct.pack(
        "<8sIIIIIIHHI",
        SECTION,
        len(blob),
        section_rva,
        raw_size,
        raw_offset,
        0,
        0,
        0,
        0,
        0x60000020,
    )
    struct.pack_into(
        "<H",
        patched,
        pe.FILE_HEADER.get_field_absolute_offset("NumberOfSections"),
        len(pe.sections) + 1,
    )
    struct.pack_into(
        "<I",
        patched,
        pe.OPTIONAL_HEADER.get_field_absolute_offset("SizeOfImage"),
        align(section_rva + len(blob), pe.OPTIONAL_HEADER.SectionAlignment),
    )
    struct.pack_into(
        "<I",
        patched,
        pe.OPTIONAL_HEADER.get_field_absolute_offset("SizeOfCode"),
        pe.OPTIONAL_HEADER.SizeOfCode + raw_size,
    )
    struct.pack_into(
        "<I",
        patched,
        pe.OPTIONAL_HEADER.get_field_absolute_offset("CheckSum"),
        0,
    )

    output_pe = pefile.PE(data=bytes(patched))
    struct.pack_into(
        "<I",
        patched,
        output_pe.OPTIONAL_HEADER.get_field_absolute_offset("CheckSum"),
        output_pe.generate_checksum(),
    )
    output = bytes(patched)
    return output, {
        "input_sha256": digest,
        "output_sha256": hashlib.sha256(output).hexdigest(),
        "section_va": section_va,
        "section_size": len(blob),
        "symbols": symbols,
        "code_ranges": code_ranges,
        "changes": changes,
        "instrument_signature": {
            "equipment_flags_offset": EQUIPMENT_FLAGS_OFFSET,
            "equipment_flags": INSTRUMENT_EQUIPMENT_FLAGS,
            "stance": 0,
            "hand": 1,
        },
    }


def main() -> None:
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
    print(f"Built: {args.output}")
    print(f"SHA-256: {report['output_sha256']}")
    print("Instrument renderer scale: 1.0 in every weapon slot")


if __name__ == "__main__":
    main()
