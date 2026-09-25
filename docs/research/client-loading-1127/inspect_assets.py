"""Summarize installed assets using only canonical tiny-mpk for archive I/O.

Extracted copyrighted payloads stay in a caller-selected scratch directory.
The report contains hashes, inventories, and small format examples only.
"""
import argparse
import configparser
import hashlib
import json
from pathlib import Path
import re
import subprocess

TINY = Path(r'D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll')


def digest(path):
    data = path.read_bytes()
    return {'path': str(path), 'size': len(data), 'sha256': hashlib.sha256(data).hexdigest()}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--client', type=Path, default=Path(r'C:\games\btnew'))
    parser.add_argument('--scratch', type=Path, required=True)
    parser.add_argument('--out', type=Path, required=True)
    args = parser.parse_args()
    if not TINY.exists():
        raise SystemExit('Canonical tiny-mpk is missing')
    report = {'tiny_mpk': digest(TINY), 'runtime_policy': 'dotnet --roll-forward Major', 'archives': []}
    targets = [('registry', 'zones/zones.mpk', ['zones.dat']),
               ('outdoor', 'frontiers/zones/zone000/dat000.mpk', ['sector.dat','nifs.csv','fixtures.csv']),
               ('override', 'frontiers/zones/zone000/csv000.mpk', ['sector.dat','nifs.csv','fixtures.csv']),
               ('dungeon', 'zones/zone125/dat125.mpk', []),
               ('module', 'zones/Dnifs/cave_entrance.npk', []),
               ('figure', 'figures/fig3/fig001.mpk', []),
               ('skeleton', 'figures/fig3/sfig001.mpk', []),
               ('game', 'gamedata.mpk', ['monnifs.csv','monsters.csv','animnifs.csv','fig3parts.csv','fig3map.csv','skins.csv'])]
    for label, relative, entries in targets:
        source = args.client / relative
        if not source.exists():
            report['archives'].append({'path': str(source), 'missing': True})
            continue
        dest = args.scratch / label
        dest.mkdir(parents=True, exist_ok=True)
        cmd = ['dotnet', '--roll-forward', 'Major', str(TINY)]
        listing = subprocess.run(cmd+['list', str(source)], capture_output=True, text=True, check=True)
        subprocess.run(cmd+['extract', str(source), *entries, '-o', str(dest)], capture_output=True, text=True, check=True)
        record = {**digest(source), 'label': label, 'inventory': listing.stdout.replace('\u0000', '').splitlines(), 'extracted': []}
        for file in sorted(dest.iterdir()):
            if not file.is_file():
                continue
            item = digest(file)
            item['path'] = file.name
            if file.suffix.lower() == '.nif':
                item['header'] = file.read_bytes()[:100].split(b'\n')[0].decode('ascii', errors='replace')
            elif file.suffix.lower() in ('.csv','.chunk','.place','.dat'):
                lines = file.read_text(encoding='latin1').splitlines()
                item['line_count'] = len(lines)
                if file.name.lower() != 'zones.dat':
                    item['first_lines'] = lines[:4]
            record['extracted'].append(item)
        report['archives'].append(record)
    registry = configparser.ConfigParser(strict=False, interpolation=None)
    raw_registry = (args.scratch/'registry/zones.dat').read_text(encoding='utf-8-sig')
    # This installed registry contains bare editorial headings. Retain section
    # and key lines for this summary; this is not a client-parser emulator.
    registry.read_string('\n'.join(line for line in raw_registry.splitlines()
                                  if re.match(r'^\s*(\[[^]]+\]|[A-Za-z0-9_]+\s*=)', line)))
    report['registry_parse_note'] = 'UTF-8 BOM removed; non-section/non-key editorial lines omitted for summary only.'
    report['registry_examples'] = {name: dict(registry[name]) for name in ['zone000','region239','zone125','region125'] if name in registry}
    report['loose_files'] = [digest(args.client/name) for name in ['default.ini','default1920.ini','ui/uimain.xml','ui/atlantis/assets.xml','ui/atlantis/base.xml','ui/atlantis/clock_window.xml']]
    args.out.write_text(json.dumps(report, indent=2)+'\n', encoding='utf-8')
    print(f"Inspected {len(report['archives'])} archives -> {args.out}")


if __name__ == '__main__':
    main()
