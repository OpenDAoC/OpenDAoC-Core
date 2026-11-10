"""Build the Win32 zoning payload. Run with x86 MSVC, Keystone and Capstone."""
import argparse
import json
from pathlib import Path
import struct
import subprocess
from tempfile import TemporaryDirectory

from capstone import Cs, CS_ARCH_X86, CS_MODE_32
from keystone import Ks, KS_ARCH_X86, KS_MODE_32
import pefile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
CODE_BASE = 0x0e000000
DATA_BASE = 0x0f000000
DATA_SIZE = 4096

UI_BUILD = 0x000
LOG_OPEN = 0x080
LOG_FLUSH = 0x100
LOG_CLOSE = 0x140
SELECT_SECTION = 0x180
INDEX_WORKER = 0x200
CATALOG_LOAD = 0x600
INFLATE = 0x680
DECODER_IMAGE = 0x1000

HOOKS = (
    (0x493efd, "e80da2feff", UI_BUILD),
    (0x4e986a, "e82a792400", LOG_OPEN),
    (0x4e98a9, "e8f4752800", LOG_FLUSH),
    (0x4e98af, "e8267e2800", LOG_CLOSE),
    (0x4f82b5, "e854972300", SELECT_SECTION),  # map zone definitions
    (0x4f84e9, "e820952300", SELECT_SECTION),  # map region definitions
    (0x4f88d9, "e830912300", SELECT_SECTION),  # map area definitions
    (0x455265, "e8a4c72d00", SELECT_SECTION),  # world zone definitions
    (0x4442f4, "e89a0d0100", CATALOG_LOAD),
    (0x7325bb, "e8d7190000", INFLATE),  # original archive CRC has passed
)

ASSEMBLER = Ks(KS_ARCH_X86, KS_MODE_32)
DISASSEMBLER = Cs(CS_ARCH_X86, CS_MODE_32)
DISASSEMBLER.detail = True


def compile_worker():
    """Extract the standalone Lookup routine from its x86 COFF section."""
    with TemporaryDirectory() as directory:
        obj = Path(directory) / "catalog_index.obj"
        subprocess.run(["cl", "/nologo", "/c", "/O2", "/GS-", "/Zl", "/std:c17",
                        f"/Fo{obj}", str(HERE / "catalog_index.c")], check=True)
        data = obj.read_bytes()
    machine, sections, _, symbols, count, opt_size, _ = struct.unpack_from("<HHIIIHH", data)
    if machine != 0x14c or opt_size:
        raise ValueError("Expected x86 COFF from the MSVC compiler")
    for i in range(count):
        name, value, section = struct.unpack_from("<8sIh", data, symbols + 18*i)
        # COFF names longer than eight bytes are in the string table.
        if name[:4] == bytes(4):
            start = symbols + 18*count + struct.unpack_from("<I", name, 4)[0]
            name = data[start:data.index(b"\0", start)]
        if name.rstrip(b"\0") == b"@Lookup@16":
            if value or not 1 <= section <= sections:
                raise ValueError("The worker must begin its own section")
            _, _, _, size, offset, _, _, relocations, _, _ = struct.unpack_from(
                "<8sIIIIIIHHI", data, 20 + 40*(section-1))
            if relocations or not size:
                raise ValueError("The worker must be self-contained")
            return data[offset:offset+size]
    raise ValueError("Lookup symbol was missing")


def assemble(source, address):
    return bytes(ASSEMBLER.asm(source, addr=address)[0])


def build(code, data, worker, decode_offset):
    owner = data
    log = data + 4
    index = data + 0x100
    catalog_owner = data + 8
    chunks = {
        # CreateInterface is cdecl with five arguments. Enable logging scope
        # only for the original re-entry branch, which rebuilds the same UI.
        UI_BUILD: f"""
            cmp dword ptr [esp+16], 0
            je original
            mov edx, dword ptr fs:[0x24]
            xor eax, eax
            lock cmpxchg dword ptr [{owner}], edx
            jne original
            push dword ptr [esp+20]
            push dword ptr [esp+20]
            push dword ptr [esp+20]
            push dword ptr [esp+20]
            push dword ptr [esp+20]
            call 0x47e10f
            add esp, 20
            mov edx, dword ptr [{log}]
            mov dword ptr [{log}], 0
            mov dword ptr [{owner}], 0
            test edx, edx
            je done
            push eax
            push edx
            call 0x7716da
            add esp, 4
            pop eax
        done:
            ret
        original:
            jmp 0x47e10f
        """,
        # Only the diagnostic logger's own calls use these wrappers. A
        # failed open is retried by the next line, as in the original.
        LOG_OPEN: f"""
            mov eax, dword ptr fs:[0x24]
            cmp eax, dword ptr [{owner}]
            jne original
            mov eax, dword ptr [{log}]
            test eax, eax
            jne done
            push dword ptr [esp+12]
            push dword ptr [esp+12]
            push dword ptr [esp+12]
            call 0x731199
            add esp, 12
            mov dword ptr [{log}], eax
        done:
            ret
        original:
            jmp 0x731199
        """,
        # The stock selector receives the reader in ECX and pops one
        # stack argument. Save ECX for the fallback before calling C.
        SELECT_SECTION: f"""
            push ecx
            push {index}
            push dword ptr [esp+12]
            call {code+INDEX_WORKER}
            pop ecx
            cmp eax, -1
            je original
            ret 4
        original:
            jmp 0x731a0e
        """,
        CATALOG_LOAD: f"""
            mov edx, dword ptr fs:[0x24]
            xor eax, eax
            lock cmpxchg dword ptr [{catalog_owner}], edx
            jne original
            push dword ptr [esp+4]
            call 0x455093
            add esp, 4
            mov dword ptr [{catalog_owner}], 0
            ret
        original:
            jmp 0x455093
        """,
        INFLATE: f"""
            mov eax, dword ptr fs:[0x24]
            cmp eax, dword ptr [{catalog_owner}]
            jne original
            push dword ptr [esp+16]
            push dword ptr [esp+16]
            push dword ptr [esp+16]
            push dword ptr [esp+16]
            call {code+decode_offset}
            add esp, 16
            test eax, eax
            jne original
            ret
        original:
            jmp 0x733f97
        """,
    }
    for offset, original in ((LOG_FLUSH, 0x770ea2), (LOG_CLOSE, 0x7716da)):
        chunks[offset] = f"""
            mov eax, dword ptr fs:[0x24]
            cmp eax, dword ptr [{owner}]
            jne original
            mov eax, dword ptr [{log}]
            cmp eax, dword ptr [esp+4]
            jne original
            xor eax, eax
            ret
        original:
            jmp {original}
        """
    blocks = {offset: assemble(source, code+offset) for offset, source in chunks.items()}
    blocks[INDEX_WORKER] = worker
    image = bytearray()
    for offset, block in sorted(blocks.items()):
        if len(image) > offset:
            raise ValueError("Two payload routines overlap")
        image.extend(b"\xcc" * (offset-len(image)))
        image.extend(block)
    return bytes(image), blocks


def signed_factor(before, after, delta):
    diff = (after-before) & 0xffffffff
    if diff not in (0, delta, (-delta) & 0xffffffff):
        raise ValueError("Unsupported relocation")
    return 0 if diff == 0 else (1 if diff == delta else -1)


def word(data, offset):
    return struct.unpack_from("<I", data, offset)[0]


def decoder_sections(path):
    pe = pefile.PE(str(path))
    if (pe.FILE_HEADER.Machine != 0x14c or pe.OPTIONAL_HEADER.AddressOfEntryPoint
            or any(pe.OPTIONAL_HEADER.DATA_DIRECTORY[i].Size for i in (1, 9, 13))):
        raise ValueError("Expected an import-free x86 decoder without an entry point or TLS")
    exports = {s.name: s.address for s in pe.DIRECTORY_ENTRY_EXPORT.symbols}
    fixups = []
    for group in pe.DIRECTORY_ENTRY_BASERELOC:
        for entry in group.entries:
            if entry.type == 3:  # IMAGE_REL_BASED_HIGHLOW
                fixups.append((DECODER_IMAGE+entry.rva, 1, 0))
            elif entry.type != 0:
                raise ValueError("Unexpected decoder relocation")
    pe.relocate_image(CODE_BASE+DECODER_IMAGE)
    regions = []
    for section in pe.sections:
        if section.Name.rstrip(b"\0") == b".reloc":
            continue
        executable = bool(section.Characteristics & 0x20000000)
        writable = bool(section.Characteristics & 0x80000000)
        if executable and writable:
            raise ValueError("Writable decoder code")
        protection = 0x20 if executable else (4 if writable else 2)
        raw = section.get_data()
        size = max(len(raw), section.Misc_VirtualSize)
        offset = DECODER_IMAGE + section.VirtualAddress
        if offset % 4096:
            raise ValueError("Decoder sections must begin at page boundaries")
        regions.append((offset, size, protection, raw))
    if not all(any(start <= offset and offset+4 <= start+len(raw)
                   for start, _, _, raw in regions) for offset, _, _ in fixups):
        raise ValueError("Decoder relocation outside a mapped section")
    return DECODER_IMAGE + exports[b"Decode"], regions, fixups


def generate(decoder):
    worker = compile_worker()
    decode_offset, decoder_regions, decoder_fixups = decoder_sections(decoder)
    code, blocks = build(CODE_BASE, DATA_BASE, worker, decode_offset)
    delta = 0x110000
    moved_code = build(CODE_BASE+delta, DATA_BASE, worker, decode_offset)[0]
    moved_data = build(CODE_BASE, DATA_BASE+delta, worker, decode_offset)[0]
    relocations = []
    for offset, block in blocks.items():
        if offset == INDEX_WORKER:
            continue
        for instruction in DISASSEMBLER.disasm(block, CODE_BASE+offset):
            for field in ("imm", "disp"):
                if getattr(instruction, f"{field}_size") != 4:
                    continue
                field_offset = instruction.address-CODE_BASE+getattr(instruction, f"{field}_offset")
                a = word(code, field_offset)
                c = signed_factor(a, word(moved_code, field_offset), delta)
                d = signed_factor(a, word(moved_data, field_offset), delta)
                if c or d:
                    relocations.append((field_offset, c, d))
    # Independently assemble at different code and data bases to ensure
    # the records cover every address-bearing field.
    c_shift, d_shift = 0x27500000, 0x2c000000
    relocated = bytearray(code)
    for offset, c, d in relocations:
        struct.pack_into("<I", relocated, offset,
                         (word(code, offset) + c*c_shift + d*d_shift) & 0xffffffff)
    if bytes(relocated) != build(CODE_BASE+c_shift, DATA_BASE+d_shift, worker, decode_offset)[0]:
        raise ValueError("Payload relocation mismatch")
    if len(code) > DECODER_IMAGE:
        raise ValueError("The stubs overlap the decoder")
    code = bytearray(code)
    regions = [(0, DECODER_IMAGE, 0x20)]
    for offset, size, protection, raw in sorted(decoder_regions):
        if offset < len(code):
            raise ValueError("Overlapping decoder sections")
        code.extend(bytes(offset-len(code)))
        code.extend(raw)
        code.extend(bytes(size-len(raw)))
        regions.append((offset, size, protection))
    relocations.extend(decoder_fixups)
    writes = [dict(address=address, expected=expected,
                   bytes=(b"\xe8" + struct.pack("<i", CODE_BASE+offset-address-5)).hex(),
                   relocations=[(1, 1, 0)]) for address, expected, offset in HOOKS]
    return dict(codeBase=CODE_BASE, dataBase=DATA_BASE, dataSize=DATA_SIZE,
                code=code.hex(), relocations=relocations, regions=regions, writes=writes)


def write_outputs(payload):
    warning = "// Generated by tools/client-zoning/generate.py; do not edit.\n"
    ts = ROOT / "apps/launcher/node-src/native/world-entry-payload.ts"
    ts.write_text(warning + "export const worldEntryPayload = "
                  + json.dumps(payload, indent=2) + " as const;\n", encoding="utf-8")
    h = ROOT / "apps/launcher/native/btui-ingame/src/world_entry_payload.generated.h"
    lines = [warning.rstrip(), "#pragma once", "", "namespace bt_world_entry {",
             f"constexpr std::uint32_t code_base = 0x{CODE_BASE:x};",
             f"constexpr std::uint32_t data_base = 0x{DATA_BASE:x};",
             f"constexpr std::size_t data_size = {DATA_SIZE};",
             "constexpr char code_hex[] ="]
    text = payload["code"]
    lines += ['    "' + text[i:i+120] + '"' for i in range(0, len(text), 120)]
    lines[-1] += ";"
    lines += ["inline const std::vector<bt_draw_distance::Relocation> relocations = {"]
    lines += [f"    {{{a}, {c}, {d}}}," for a,c,d in payload["relocations"]]
    lines += ["};", "struct Region { std::size_t offset, size; DWORD protection; };",
              "inline const Region regions[] = {"]
    lines += [f"    {{{offset}, {size}, {protection}}}," for offset,size,protection in payload["regions"]]
    lines += ["};", "struct Hook { std::uintptr_t address; const char* expected; const char* code; };",
              "inline const Hook hooks[] = {"]
    lines += [f'    {{0x{w["address"]:x}, "{w["expected"]}", "{w["bytes"]}"}},' for w in payload["writes"]]
    lines += ["};", "}  // namespace bt_world_entry"]
    h.write_text("\n".join(lines) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("decoder", type=Path)
    write_outputs(generate(parser.parse_args().decoder))
