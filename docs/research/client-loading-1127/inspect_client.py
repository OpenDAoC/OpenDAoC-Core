"""Static, read-only PE inspection; never executes the client or reads MPK files.

Requires pefile and capstone. scan emits a fingerprint and candidate string
operand locations; disasm emits instruction slices, not decompiler output.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import struct

import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_32

PATTERN = re.compile(r'zone|dungeon|\.nif|NiStream|NetImmerse|Gamebryo|\.ini|profile|uimain|\.xml|skin|charact|figure|player|\.kfm|\.kf\b|anim|\.mpk|\.npk', re.I)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['scan', 'disasm'])
    parser.add_argument('--binary', type=Path, default=Path(r'C:\games\btnew\game1127.dll'))
    parser.add_argument('--out', type=Path, required=True)
    parser.add_argument('--pattern', help='Optional regex for the scan string selection')
    parser.add_argument('--ranges', nargs='*', default=[], help='Hex preferred-VA start:end slices')
    args = parser.parse_args()
    data = args.binary.read_bytes()
    pe = pefile.PE(data=data)
    base = pe.OPTIONAL_HEADER.ImageBase
    if pe.FILE_HEADER.Machine != 0x14c:
        raise SystemExit('Expected x86 PE')
    strings = {}
    for match in re.finditer(rb'[\x20-\x7e]{4,}', data):
        try:
            va = base + pe.get_rva_from_offset(match.start())
        except pefile.PEFormatError:
            continue
        section = pe.get_section_by_rva(va-base)
        if section is None or section.Name.rstrip(b'\0') == b'.text':
            continue
        strings[va] = match.group().decode('ascii')
    imports = {}
    for entry in getattr(pe, 'DIRECTORY_ENTRY_IMPORT', []):
        for imp in entry.imports:
            imports[imp.address] = entry.dll.decode() + '!' + (imp.name.decode() if imp.name else str(imp.ordinal))
    fingerprint = {'path': str(args.binary), 'sha256': hashlib.sha256(data).hexdigest(),
                   'size': len(data), 'image_base': hex(base), 'machine': hex(pe.FILE_HEADER.Machine),
                   'entry_point': hex(base + pe.OPTIONAL_HEADER.AddressOfEntryPoint),
                   'characteristics': hex(pe.FILE_HEADER.Characteristics),
                   'sections': [{'name': s.Name.rstrip(b'\0').decode(), 'va': hex(base+s.VirtualAddress),
                                 'virtual_size': s.Misc_VirtualSize, 'raw_size': s.SizeOfRawData} for s in pe.sections]}
    args.out.parent.mkdir(parents=True, exist_ok=True)
    if args.mode == 'scan':
        selected = []
        for va, value in strings.items():
            if not (re.search(args.pattern, value, re.I) if args.pattern else PATTERN.search(value)):
                continue
            refs = []
            for section in pe.sections:
                if not section.Characteristics & 0x20000000:
                    continue
                raw = section.get_data()
                for match in re.finditer(re.escape(struct.pack('<I', va)), raw):
                    refs.append(hex(base + section.VirtualAddress + match.start()))
            selected.append({'va': hex(va), 'text': value, 'candidate_operand_locations': refs})
        fingerprint['imports'] = {hex(k): v for k, v in imports.items()}
        fingerprint['strings'] = selected
        args.out.write_text(json.dumps(fingerprint, indent=2), encoding='utf-8')
        print(json.dumps({k: v for k, v in fingerprint.items() if k not in ('imports','strings')}, indent=2))
        print(f'{len(selected)} selected strings; {len(imports)} imports -> {args.out}')
    else:
        md = Cs(CS_ARCH_X86, CS_MODE_32)
        lines = [json.dumps(fingerprint), 'Linear slices: starts must be checked as instruction boundaries.']
        for value in args.ranges:
            start, end = (int(x, 16) for x in value.split(':'))
            lines.append(f'\nSLICE {start:08x}:{end:08x}')
            cursor = start
            for ins in md.disasm(pe.get_data(start-base, end-start), start):
                notes = []
                for token in re.findall(r'0x[0-9a-f]+', ins.op_str):
                    addr = int(token, 16)
                    if addr in strings:
                        notes.append(repr(strings[addr]))
                    if addr in imports:
                        notes.append(imports[addr])
                lines.append(f'{ins.address:08x} {ins.bytes.hex():<24} {ins.mnemonic:8} {ins.op_str}' + (' ; ' + ' | '.join(notes) if notes else ''))
                cursor = ins.address + ins.size
            if cursor != end:
                lines.append(f'NOTE: decoded through {cursor:08x}, requested end {end:08x}.')
        args.out.write_text('\n'.join(line.rstrip() for line in lines)+'\n', encoding='utf-8')
        print(f'{len(lines)} lines -> {args.out}')


if __name__ == '__main__':
    main()
