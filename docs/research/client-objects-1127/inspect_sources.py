"""Record source provenance, packet constants and effective packet-library methods.

This is a scoped textual inventory, not a C# compiler or protocol verifier.
Archive payloads are read only after canonical tiny-mpk extraction.
"""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import re
import subprocess

METHODS = ['SendPlayerCreate','SendNPCCreate','SendObjectCreate','SendMovingObjectCreate',
           'SendObjectUpdate','SendLivingEquipmentUpdate','SendModelChange','SendModelAndSizeChange',
           'SendPlayerModelTypeChange','SendLivingDataUpdate','SendObjectRemove','SendObjectDelete',
           'SendPlayerPositionAndObjectID','SendPlayerJump','SendPlayerDied','SendPlayerRevive',
           'SendCombatAnimation','SendSpellCastAnimation','SendSpellEffectAnimation',
           'SendEmoteAnimation','SendRiding','SendDoorState','SendChangeTarget','SendPetWindow',
           'SendInventoryItemsUpdate','SendUpdatePlayer','SendPlayerInitFinished']


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path(__file__).resolve().parents[3])
    parser.add_argument('--tables', type=Path, required=True)
    parser.add_argument('--client', type=Path, default=Path(r'C:\games\btnew'))
    parser.add_argument('--out', type=Path, required=True)
    args = parser.parse_args()
    root = args.root.resolve()
    server = root/'GameServer/packets/Server'
    classes = {}
    for file in server.glob('PacketLib*.cs'):
        source = file.read_text(encoding='utf-8-sig')
        match = re.search(r'public class (PacketLib\d+)\s*:\s*(\w+)',source)
        if match:
            classes[match[1]] = (match[2], file, source)
    chain = []
    effective = {}
    current = 'PacketLib1127'
    files = set()
    while current in classes:
        parent,file,source = classes[current]
        chain.append(current)
        files.add(file)
        for name in METHODS:
            if name in effective: continue
            match = re.search(r'public\s+(?:(?:override|virtual|async)\s+)*void\s+'+name+r'\s*\(',source)
            if match:
                effective[name] = {'class':current,'path':str(file.relative_to(root)).replace('\\','/'),
                                   'line':source[:match.start()].count('\n')+1}
        current = parent
    extras = ['GameServer/ECS-Services/ClientService.cs','GameServer/gameobjects/GameObject.cs',
              'GameServer/gameobjects/GamePlayer.cs','GameServer/gameobjects/GameNPC.cs',
              'GameServer/gameobjects/WorldInventoryItem.cs','GameServer/world/Region.cs',
              'CoreBase/Network/PacketOut.cs','GameServer/ECS-Effects/StealthECSEffect.cs']
    handlers = ['PlayerCreationRequestHandler','CreateObjectRequestHandler','ObjectUpdateRequestHandler',
                'PlayerTargetHandler','ObjectInteractRequestHandler','PlayerGroundTargetHandler',
                'PlayerPositionUpdateHandler','PlayerHeadingUpdateHandler','PlayerPickUpRequestHandler',
                'PlayerAttackRequestHandler','WorldInitRequestHandler','PlayerInitRequestHandler']
    files.update(root/x for x in extras)
    files.update(root/f'GameServer/packets/Client/168/{x}.cs' for x in handlers)
    files.update(server/x for x in ['IPacketLib.cs','AbstractPacketLib.cs','GSTCPPacketOut.cs','GSUDPPacketOut.cs'])
    source = (server/'IPacketLib.cs').read_text(encoding='utf-8-sig')
    enums = {}
    for name in ['eServerPackets','eClientPackets']:
        body = re.search(r'enum '+name+r'\s*:\s*byte\s*\{([^}]+)',source,re.S)[1]
        enums[name] = {name:hex(int(value,16)) for name,value in re.findall(r'(\w+)\s*=\s*0x([0-9a-fA-F]+)',body)}
    assets = []
    for filename in ['objects.csv','items.csv']:
        file=args.tables/filename
        with file.open(encoding='latin1',newline='') as stream:
            rows=list(csv.reader(stream))
        assets.append({'name':filename,'sha256':digest(file),'size':file.stat().st_size,
                       'records_including_headers':len(rows),'example_rows':rows[:3]})
    report = {'date':'2026-09-25','git_head':subprocess.run(['git','rev-parse','HEAD'],cwd=root,capture_output=True,text=True,check=True).stdout.strip(),
              'note':'Hashes describe actual working-tree source, including pre-existing edits. Method inventory selects the nearest declaration by name; overload dispatch needs manual inspection.',
              'inheritance_chain':chain,'effective_methods':effective,'packet_constants':enums,
              'sources':[{'path':str(f.relative_to(root)).replace('\\','/'),'sha256':digest(f)} for f in sorted(files)],
              'extracted_tables':assets,
              'gamedata_source':{'path':str(args.client/'gamedata.mpk'),'sha256':digest(args.client/'gamedata.mpk')},
              'tiny_mpk':{'path':r'D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll',
                          'sha256':digest(Path(r'D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll'))}}
    args.out.write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(f'{len(files)} source hashes, {len(effective)} effective methods, 2 table summaries -> {args.out}')
    for name in ['SendObjectCreate','SendPlayerCreate','SendNPCCreate','SendObjectUpdate','SendLivingEquipmentUpdate','SendLivingDataUpdate']:
        print(name, effective[name]['class'])


if __name__ == '__main__':
    main()
