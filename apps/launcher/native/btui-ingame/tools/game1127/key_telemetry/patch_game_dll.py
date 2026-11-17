"""Puts the key telemetry of btkey.c inside game1127.dll.

    python patch_game_dll.py --dll game1127.dll --code build/Release/btkey.dll --out game1127.keys.dll
    python patch_game_dll.py --dll game1127.keys.dll --check

The image size and timestamp do not change, so the launcher's runtime patches still
accept the client. Every byte that is replaced is checked first; a DLL that does not
match is refused and nothing is written.
"""
import argparse
import struct
import sys

IMAGE_BASE = 0x00400000
# Spare room after the existing code in the .btui page.
CODE_VA = 0x0247C200
CODE_LIMIT = 0x0247D000
BTUI_SECTION = b".btui"
BTUI_USED = 0x122
MARKER = b"BTKEY1\x00\x00"
# Call sites that get redirected: (va, original bytes, export, description).
SITES = [
    (0x0079BB42, bytes.fromhex("e847c7c8ff"), "BtKeySend", "send inside the BT stamp routine"),
    (0x00454070, bytes.fromhex("ff1514c37900"), "BtKeyDispatch", "DispatchMessageA in the main loop"),
    (0x00733D0E, bytes.fromhex("ff1514c37900"), "BtKeyDispatch", "DispatchMessageA in the second loop"),
]
# btkey.c keeps its state here: after .data's virtual size, inside its last page.
STATE_VA = 0x02479600
STATE_SIZE = 0x920


class Pe:
    def __init__(self, data):
        self.data = bytearray(data)
        self.pe = struct.unpack_from("<I", self.data, 0x3C)[0]
        if self.data[self.pe:self.pe + 4] != b"PE\0\0":
            raise ValueError("not a PE file")
        self.count = struct.unpack_from("<H", self.data, self.pe + 6)[0]
        self.optional = self.pe + 24
        self.table = self.optional + struct.unpack_from("<H", self.data, self.pe + 20)[0]
        self.base = struct.unpack_from("<I", self.data, self.optional + 28)[0]

    def sections(self):
        for index in range(self.count):
            at = self.table + 40 * index
            name = bytes(self.data[at:at + 8]).rstrip(b"\0")
            vsize, rva, rsize, raw = struct.unpack_from("<IIII", self.data, at + 8)
            yield at, name, rva, vsize, raw, rsize

    def offset(self, va):
        rva = va - self.base
        for _, _, start, vsize, raw, rsize in self.sections():
            if start <= rva < start + max(vsize, rsize) and rva - start < rsize:
                return raw + rva - start
        raise ValueError(f"VA {va:#x} is not in the file")

    def directory(self, index):
        return struct.unpack_from("<II", self.data, self.optional + 96 + 8 * index)


def load_code(path):
    """Returns (bytes rebased to CODE_VA + len(MARKER), {export: va})."""
    pe = Pe(open(path, "rb").read())
    text = [s for s in pe.sections() if s[1] == b".text"]
    others = [s[1] for s in pe.sections() if s[1] not in (b".text", b".reloc", b".edata", b".rdata")]
    if len(text) != 1 or others:
        raise ValueError(f"{path}: expected only code, exports and relocations, found {others or 'no .text'}")
    _, _, text_rva, text_vsize, text_raw, _ = text[0]
    code = bytearray(pe.data[text_raw:text_raw + text_vsize])
    target = CODE_VA + len(MARKER)
    delta = target - (pe.base + text_rva)

    reloc_rva, reloc_size = pe.directory(5)
    at = pe.offset(pe.base + reloc_rva) if reloc_size else 0
    end = at + reloc_size
    while at < end:
        page, block = struct.unpack_from("<II", pe.data, at)
        if block < 8:
            break
        for index in range((block - 8) // 2):
            entry = struct.unpack_from("<H", pe.data, at + 8 + 2 * index)[0]
            kind, low = entry >> 12, entry & 0xFFF
            if kind == 0:
                continue
            if kind != 3:
                raise ValueError(f"unsupported relocation type {kind}")
            where = page + low - text_rva
            if not 0 <= where <= len(code) - 4:
                raise ValueError("a relocation points outside the code")
            value = struct.unpack_from("<I", code, where)[0]
            if not text_rva <= value - pe.base < text_rva + text_vsize:
                raise ValueError("the code refers to memory outside itself; it must have no data of its own")
            struct.pack_into("<I", code, where, (value + delta) & 0xFFFFFFFF)
        at += block

    import_rva, import_size = pe.directory(1)
    if import_size:
        raise ValueError("the code must not import anything")

    export_rva, _ = pe.directory(0)
    exports = {}
    if export_rva:
        e = pe.offset(pe.base + export_rva)
        count = struct.unpack_from("<I", pe.data, e + 24)[0]
        functions, names, ordinals = struct.unpack_from("<III", pe.data, e + 28)
        for index in range(count):
            name_rva = struct.unpack_from("<I", pe.data, pe.offset(pe.base + names) + 4 * index)[0]
            name_at = pe.offset(pe.base + name_rva)
            name = bytes(pe.data[name_at:pe.data.index(b"\0", name_at)]).decode()
            ordinal = struct.unpack_from("<H", pe.data, pe.offset(pe.base + ordinals) + 2 * index)[0]
            rva = struct.unpack_from("<I", pe.data, pe.offset(pe.base + functions) + 4 * ordinal)[0]
            exports[name.lstrip("_").split("@")[0]] = target + rva - text_rva
    return bytes(code), exports


def find_btui(pe):
    for at, name, rva, vsize, raw, rsize in pe.sections():
        if name == BTUI_SECTION:
            return at, rva, vsize, raw, rsize
    raise ValueError("this client has no .btui section")


def is_patched(pe):
    _, rva, _, raw, _ = find_btui(pe)
    at = raw + CODE_VA - (pe.base + rva)
    return bytes(pe.data[at:at + len(MARKER)]) == MARKER


def patch(dll_path, code_path, out_path):
    pe = Pe(open(dll_path, "rb").read())
    if pe.base != IMAGE_BASE:
        raise ValueError("unexpected image base")
    if is_patched(pe):
        raise ValueError("this DLL already has key telemetry")
    header, rva, vsize, raw, rsize = find_btui(pe)
    if pe.base + rva + rsize < CODE_LIMIT or vsize > BTUI_USED:
        raise ValueError(".btui is not laid out as expected")
    code, exports = load_code(code_path)
    blob = MARKER + code
    if CODE_VA + len(blob) > CODE_LIMIT:
        raise ValueError(f"the code is {len(blob)} bytes; only {CODE_LIMIT - CODE_VA} fit")
    start = raw + CODE_VA - (pe.base + rva)
    if any(pe.data[start:raw + rsize]):
        raise ValueError("the spare room in .btui is not empty")

    # The state area must be past .data's virtual size but inside its last page.
    data = [s for s in pe.sections() if s[1] == b".data"]
    data_end = pe.base + data[0][2] + data[0][3]
    page_end = (data_end + 0xFFF) & ~0xFFF
    if not (data_end <= STATE_VA and STATE_VA + STATE_SIZE <= page_end):
        raise ValueError("the state area does not fit in .data's last page")

    for va, original, _, what in SITES:
        at = pe.offset(va)
        if bytes(pe.data[at:at + len(original)]) != original:
            raise ValueError(f"{what} at {va:#x} is not the expected instruction")

    pe.data[start:start + len(blob)] = blob
    # Cover the new code with the section's virtual size (same page, image size unchanged).
    struct.pack_into("<I", pe.data, header + 8, CODE_VA + len(blob) - (pe.base + rva))
    for va, original, export, _ in SITES:
        at = pe.offset(va)
        rel = (exports[export] - (va + 5)) & 0xFFFFFFFF
        replacement = b"\xE8" + struct.pack("<I", rel) + b"\x90" * (len(original) - 5)
        pe.data[at:at + len(original)] = replacement
    open(out_path, "wb").write(pe.data)
    print(f"wrote {out_path}: {len(code)} bytes of code at {CODE_VA + len(MARKER):#x}, "
          + ", ".join(f"{name} {va:#x}" for name, va in sorted(exports.items())))


def check(dll_path):
    pe = Pe(open(dll_path, "rb").read())
    patched = is_patched(pe)
    print(f"{dll_path}: key telemetry {'present' if patched else 'absent'}")
    for va, original, export, what in SITES:
        at = pe.offset(va)
        now = bytes(pe.data[at:at + len(original)])
        state = "original" if now == original else ("redirected" if now[0] == 0xE8 else "unknown")
        print(f"  {va:#010x} {what}: {state}")
    return 0 if patched else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--dll", required=True, help="game1127.dll to read")
    parser.add_argument("--code", help="btkey.dll built from btkey.c")
    parser.add_argument("--out", help="where to write the patched copy (never the input)")
    parser.add_argument("--check", action="store_true", help="only report whether the DLL is patched")
    args = parser.parse_args()
    if args.check:
        return check(args.dll)
    if not args.code or not args.out:
        parser.error("--code and --out are required to patch")
    import os
    if os.path.abspath(args.out) == os.path.abspath(args.dll):
        parser.error("--out must be a different file from --dll")
    try:
        patch(args.dll, args.code, args.out)
    except ValueError as error:
        print(f"refused: {error}", file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
