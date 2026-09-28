"""Extract verified switch tables; targets are case blocks, not named handlers."""
import argparse
import hashlib
import json
import struct
from pathlib import Path

import pefile

EXPECTED = '1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--binary', type=Path, required=True)
    parser.add_argument('--out', type=Path, required=True)
    args = parser.parse_args()
    data = args.binary.read_bytes()
    digest = hashlib.sha256(data).hexdigest()
    if digest != EXPECTED:
        raise SystemExit('Different build: switch table addresses must be re-established.')
    pe = pefile.PE(data=data)
    base = pe.OPTIONAL_HEADER.ImageBase

    def target(table, index):
        return hex(struct.unpack('<I', pe.get_data(table - base + index * 4, 4))[0])

    selectors = pe.get_data(0x4115aa - base, 250)
    primary = [{'opcode': hex(op), 'selector': selectors[op - 2],
                'case_va': target(0x4113ea, selectors[op - 2])}
               for op in range(2, 252)]
    secondary = [{'opcode': hex(op), 'case_va': target(0x4116a6, op - 0x20)}
                 for op in range(0x20, 0x30)]
    result = {'sha256': digest, 'dispatcher': '0x410556',
              'note': 'Primary table requires state[0x104a794] == 1. Secondary table is only part of the subsequent comparison tree. Case targets are not semantic handler names.',
              'primary': primary, 'secondary_20_2f': secondary}
    args.out.write_text(json.dumps(result, indent=2) + '\n', encoding='utf-8')
    print(f'{len(primary)} primary and {len(secondary)} secondary entries -> {args.out}')


if __name__ == '__main__':
    main()
