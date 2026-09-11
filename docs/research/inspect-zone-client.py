"""Read-only, build-specific evidence for ../client-zone-creation-guide.md.

Requires pefile and capstone. Does not execute the DLL or read any MPK archive.
Output is a report, not a decompiler result or a guarantee of runtime behavior.
"""

import argparse
import hashlib
from pathlib import Path
import re

import capstone
import pefile


EXPECTED_SHA256 = "91a7c8fc01dfe9174641d8c615fd698bd49e4d7806be988c751a23a36781a0cd"
EXPECTED_BASE = 0x400000

# Starts are instruction boundaries established for the fingerprint above.
# Ends are exclusive; these are code slices, not asserted function boundaries.
SLICES = (
    ("family path selection", 0x454C04, 0x454C44),
    ("region flags and scan initialization", 0x4551CC, 0x45527F),
    ("proxy-zone selection", 0x455349, 0x4553C3),
    ("numeric map loading", 0x455832, 0x4558B1),
    ("sector override and factors", 0x455946, 0x455A3D),
    ("river slot limit", 0x455BBC, 0x455BC9),
    ("zone scan limit", 0x45625A, 0x45626A),
    ("sector heights and water lookup", 0x45643F, 0x4565C6),
    ("NIF archive selection", 0x494044, 0x49411C),
    ("fixture archive selection and parser", 0x494462, 0x4946F0),
    ("fixture coordinates and sector assignment", 0x4946F0, 0x494867),
    ("river definition parsing", 0x495366, 0x4956BF),
    ("fixture angle and scale consumer", 0x4985CD, 0x49863B),
    ("terrain material manifest", 0x57A3DC, 0x57A4E7),
)

KEYWORDS = re.compile(
    r"terrain|water|sector\.dat|fixtures\.csv|nifs\.csv|zones\.dat|"
    r"zone%|region%|patch%|tex%|ter%|lod%|scalefactor|offsetfactor|"
    r"bankpoints|river%|bound\.csv|borders\.csv|toosteep|proxy_zone|"
    r"dungeon\.|city\.csv|adjacency\.csv|portals\.csv|zonejump\.csv",
    re.IGNORECASE,
)


def report(binary: bytes, allow_other_build: bool) -> str:
    digest = hashlib.sha256(binary).hexdigest()
    pe = pefile.PE(data=binary, fast_load=True)
    base = pe.OPTIONAL_HEADER.ImageBase
    lines = [
        "Blackthorn zone client static evidence",
        f"SHA256: {digest}",
        f"Size: {len(binary)}",
        f"Machine: 0x{pe.FILE_HEADER.Machine:04x}",
        f"Preferred image base: 0x{base:08x}",
        "Addresses below are preferred virtual addresses, not file offsets.",
        "Byte references below are search candidates, not validated code xrefs.",
        "",
    ]
    same_build = digest == EXPECTED_SHA256
    if not same_build:
        lines.append("WARNING: different binary fingerprint; guide addresses may be invalid.")
    executable_sections = [s for s in pe.sections if s.Characteristics & 0x20000000]
    lines.append("SELECTED ASCII STRINGS AND ABSOLUTE-ADDRESS BYTE REFERENCES")
    for match in re.finditer(rb"[ -~]{4,}", binary):
        value = match.group().decode("ascii")
        if not KEYWORDS.search(value):
            continue
        try:
            address = base + pe.get_rva_from_offset(match.start())
        except pefile.PEFormatError:
            continue
        references = []
        if address <= 0xFFFFFFFF:
            needle = address.to_bytes(4, "little")
            for section in executable_sections:
                data = section.get_data()
                pos = 0
                while True:
                    found = data.find(needle, pos)
                    if found < 0:
                        break
                    references.append(base + section.VirtualAddress + found)
                    pos = found + 1
        lines.append(f"0x{address:08x} {value}")
        lines.append("  candidate operand locations: " + ", ".join(f"0x{r:08x}" for r in references))

    if pe.FILE_HEADER.Machine != 0x14C or base != EXPECTED_BASE:
        lines.append("\nSKIPPED SLICES: expected x86 PE at preferred base 0x400000.")
    elif not same_build and not allow_other_build:
        lines.append("\nSKIPPED SLICES: hash mismatch; --allow-other-build required for exploration.")
    else:
        md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
        for name, start, end in SLICES:
            lines.extend(["", f"SLICE {name}: 0x{start:08x}..0x{end:08x} (exclusive)"])
            data = pe.get_data(start - base, end - start)
            cursor = start
            for insn in md.disasm(data, start):
                lines.append(f"{insn.address:08x}  {insn.bytes.hex(' '):<30} {insn.mnemonic} {insn.op_str}")
                cursor = insn.address + insn.size
            if cursor != end:
                lines.append(f"WARNING: slice stopped at 0x{cursor:08x}; expected 0x{end:08x}.")
    pe.close()
    return "\n".join(lines) + "\n"


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dll", type=Path)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--allow-other-build", action="store_true")
    args = parser.parse_args()
    if args.output and args.output.resolve() == args.dll.resolve():
        parser.error("the output report must not overwrite the input DLL")
    result = report(args.dll.read_bytes(), args.allow_other_build)
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(result, encoding="utf-8")
        print(f"Wrote {args.output}")
    else:
        print(result, end="")


if __name__ == "__main__":
    main()
