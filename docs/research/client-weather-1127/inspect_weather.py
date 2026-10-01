"""Read PE constants and already-extracted DAT payloads; no archive parser."""
import argparse
import configparser
import hashlib
import json
from pathlib import Path
import struct
import subprocess

import pefile

p = argparse.ArgumentParser(description=__doc__)
p.add_argument('--binary', type=Path, required=True)
p.add_argument('--sky', type=Path, required=True)
p.add_argument('--out', type=Path, required=True)
a = p.parse_args()
raw = a.binary.read_bytes()
pe = pefile.PE(data=raw)
base = pe.OPTIONAL_HEADER.ImageBase
constants = {hex(v): struct.unpack('<f', pe.get_data(v-base, 4))[0] for v in
             (0x967484, 0x967488, 0x96748c, 0x967494, 0x967588, 0x9293f8,
              0x9674a4, 0x9674c8, 0x967618, 0x967614, 0x96792c, 0x9679d8)}
dispatch = {}
for opcode in (0x7e, 0x92):
    selector = pe.get_data(0x4115aa-base+opcode-2, 1)[0]
    target = struct.unpack('<I', pe.get_data(0x4113ea-base+selector*4, 4))[0]
    dispatch[hex(opcode)] = {'selector': selector, 'case': hex(target)}
assets = []
for path in sorted(a.sky.glob('*.dat')):
    data = path.read_bytes()
    ini = configparser.ConfigParser(interpolation=None, strict=False,
                                   inline_comment_prefixes=(';', '#'))
    ini.read_string(data.decode('cp1252'))
    assets.append({'name': path.name, 'sha256': hashlib.sha256(data).hexdigest(),
                   'bytes': len(data), 'sections': {s: dict(ini[s]) for s in ini.sections()}})
repo = Path(__file__).resolve().parents[3]
sources = {}
for name in ('GameServer/managers/worldmanager/RegionWeather.cs',
             'GameServer/managers/worldmanager/WeatherManager.cs',
             'GameServer/world/DayNightCycleTimer.cs',
             'GameServer/packets/Server/PacketLib168.cs',
             'GameServer/packets/Server/IPacketLib.cs'):
    sources[name] = hashlib.sha256((repo/name).read_bytes()).hexdigest()
result = {'binary_sha256': hashlib.sha256(raw).hexdigest(), 'constants_float32': constants,
          'packet_dispatch': dispatch, 'sky_payload_count': len(assets), 'sky_payloads': assets,
          'source_head': subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=repo, text=True).strip(),
          'source_sha256': sources,
          'limits': 'Static evidence. DAT files must first be extracted with canonical tiny-mpk. No client execution.'}
a.out.write_text(json.dumps(result, indent=2)+'\n', encoding='utf-8')
print(f'{len(assets)} DAT payloads, {len(constants)} constants, {len(dispatch)} packet cases -> {a.out}')
