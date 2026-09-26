"""Read loose UI XML only; never opens MPK archives or character INI files."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re
import struct
import xml.etree.ElementTree as ET

import pefile

EXPECTED = '3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--client', type=Path, default=Path(r'C:\games\btnew'))
    parser.add_argument('--out', type=Path, required=True)
    args = parser.parse_args()
    data = (args.client / 'game1127.dll').read_bytes()
    digest = hashlib.sha256(data).hexdigest()
    if digest != EXPECTED:
        raise SystemExit('Client changed; re-establish addresses before extraction.')
    pe = pefile.PE(data=data)
    base = pe.OPTIONAL_HEADER.ImageBase
    globals_map = {}
    for start, end in [(0x99c1cc, 0x99c254), (0x99b6e8, 0x99b804)]:
        for address in range(start, end, 4):
            ptr = struct.unpack('<I', pe.get_data(address-base, 4))[0]
            if 0x79c000 <= ptr < 0x97f000:
                value = pe.get_string_at_rva(ptr-base).decode('ascii', errors='replace')
                globals_map[hex(address)] = value
    text = pe.sections[0].get_data()
    text_va = base + pe.sections[0].VirtualAddress
    callers = {}
    for target in [0x4e3f5f, 0x4f7d54, 0x4c66ca, 0x4e3ec0, 0x4b96bd]:
        callers[hex(target)] = [hex(text_va+i) for i in range(len(text)-4)
                               if text[i] == 0xe8 and text_va+i+5+struct.unpack_from('<i', text, i+1)[0] == target]
    files = []
    counts = Counter()
    for folder in ['ui', 'pregame']:
        for path in sorted((args.client / folder).rglob('*.xml')):
            raw = path.read_bytes()
            entry = {'path': path.relative_to(args.client).as_posix(),
                     'sha256': hashlib.sha256(raw).hexdigest(), 'size': len(raw)}
            try:
                root = ET.fromstring(raw)
                entry['root'] = root.tag
                entry['includes'] = [n.text.strip() for n in root if n.tag.lower() == 'include' and n.text]
                entry['definitions'] = []
                for n in root:
                    if n.tag.lower() == 'include':
                        continue
                    counts[n.tag] += 1
                    entry['definitions'].append({'type': n.tag, 'name': n.findtext('Name'),
                                                  'file': n.findtext('File'), 'window_id': n.findtext('WindowId')})
                entry['control_types'] = dict(Counter(n.tag for n in root.iter() if n.tag.endswith('Def')))
                entry['adapters'] = sorted(set(n.text.strip() for n in root.iter()
                                              if 'adapter' in n.tag.lower() and n.text and n.text.strip()))
                entry['events'] = sorted(set(n.text.strip() for n in root.iter()
                                            if n.tag.lower().endswith('event') and n.text and n.text.strip()))
            except ET.ParseError as exc:
                entry['parse_error'] = str(exc)
            files.append(entry)
    result = {'binary_sha256': digest, 'scope': 'Loose XML under ui and pregame; includes are inventoried, not simulated.',
              'tag_pointer_globals': globals_map, 'candidate_direct_callers': callers,
              'definition_counts': dict(counts), 'files': files}
    args.out.write_text(json.dumps(result, indent=2) + '\n', encoding='utf-8')
    print(f'{len(files)} XML files; {sum("parse_error" in f for f in files)} parse errors; {dict(counts)}')


if __name__ == '__main__':
    main()
