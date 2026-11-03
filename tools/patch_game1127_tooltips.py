"""Embed the freestanding native tooltip extension in the exact inspected client.

Build first with tools/native-tooltip/build.cmd. Default writes a separate candidate.
--install makes a verified original backup before atomically replacing the target.
The optional server price companion is built separately. No UI skin, MPK,
launcher, or external runtime DLL is changed by this installer.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import struct
import pefile

EXPECTED = '3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833'
PREVIOUS_RELEASES = {
    'e330e2b7978b278f218a06e0235259d774bc61c442c0ef3c58178b5ed2f6942c',
    '859e5c92c03cd3a6cacbd3790762a7606e91c286da54ef26f6db060e7df1c1b6',
    '9db2144900f80044ba121337aef852b233b1567ea71ec342b16464ced7f1ba73',
    'eef66e3be65cb80dd8e9519dabf09f22c08a5cf68eda4498e191d1e2a56e97c3',
    'a553083461080e7a5ca0d5e3d4fa0fb47de192ee7012d491690f90b811b605ae',
    'e41e8d173d7d8b476b0843c51b9b17d1c8981020179d0747904a5d39d1560989',
    'ba1d6abe610b818fde6b2b06de0b474354cfdf90b200405cd4183005dd7ab4b9',
    '705c6902efdf2f662de9eb315966b1d733f63f754da8c74512268744cf8a015f',
    '0676bca95eba50c4fb5a324a88efd82f8f037ffd295ad1bbd13d9b1879b6177d',
}
BASE = 0x400000
# Wine's 64-bit prefix commits a no-access page immediately after the client
# image at 0x02480000. Keep the fixed payload away from that image boundary.
PAYLOAD_BASE = 0x4000000
HOOKS = {
    'InitHook': (0x4d3eed, 'b84e107900'),
    'BuildHook': (0x4d7784, 'b881557900'),
    'TextHook': (0x4d4483, 'b8062b7900'),
    'RefreshTextHook': (0x4d420d, 'e8eb640400'),
    'DrawHook': (0x4d4262, '568b359cc6f600'),
    'CleanupHook': (0x4d42c4, '5657bfb0283102'),
    'PriceHook': (0x410c96, '8bf3e8c9611a00'),
    'InventoryHook': (0x410baa, '8bf3e8207f0100'),
}
def digest(data): return hashlib.sha256(data).hexdigest()
def align(n, a): return (n+a-1)//a*a

def build(original, payload):
    if digest(original) != EXPECTED:
        raise ValueError('Unsupported or already modified client; no bytes written')
    pe, extra = pefile.PE(data=original), pefile.PE(data=payload)
    for image in (pe, extra):
        if image.FILE_HEADER.Machine != 0x14c or image.OPTIONAL_HEADER.DATA_DIRECTORY[5].Size:
            raise ValueError('Expected fixed-base x86 images without relocations')
    if pe.OPTIONAL_HEADER.ImageBase != BASE or extra.OPTIONAL_HEADER.ImageBase != PAYLOAD_BASE:
        raise ValueError('Unexpected image base')
    if getattr(extra, 'DIRECTORY_ENTRY_IMPORT', None) or extra.OPTIONAL_HEADER.DATA_DIRECTORY[9].Size:
        raise ValueError('Payload must not require imports or TLS initializers')
    if pe.get_overlay_data_start_offset() is not None:
        raise ValueError('Client overlay would be lost')
    exports = {e.name.decode():PAYLOAD_BASE+e.address for e in extra.DIRECTORY_ENTRY_EXPORT.symbols if e.name}
    if not set(HOOKS).issubset(exports): raise ValueError('Missing hook export')
    out=bytearray(original)
    header=pe.sections[-1].get_file_offset()+40
    count=len(extra.sections)
    if header+count*40>pe.OPTIONAL_HEADER.SizeOfHeaders or any(out[header:header+count*40]):
        raise ValueError('Not enough unused PE section headers')
    end=max(s.VirtualAddress+max(s.Misc_VirtualSize,s.SizeOfRawData) for s in pe.sections)
    sections=[]
    for i,s in enumerate(extra.sections):
        destination=PAYLOAD_BASE-BASE+s.VirtualAddress
        rva=align(end,pe.OPTIONAL_HEADER.SectionAlignment)
        if destination<rva: raise ValueError('Payload overlaps client')
        # Windows requires contiguous section coverage. Account for the linked
        # payload's 64K image-base alignment with padding INSIDE the first section.
        prefix=destination-rva
        size=align(prefix+s.SizeOfRawData,pe.OPTIONAL_HEADER.FileAlignment)
        offset=align(len(out),pe.OPTIONAL_HEADER.FileAlignment)
        out.extend(bytes(offset-len(out)))
        data=bytes(prefix)+s.get_data()
        out.extend(data+bytes(size-len(data)))
        name=f'.btcmp{i}'.encode().ljust(8,b'\0')
        flags=s.Characteristics
        if flags & 0x20000000 and flags & 0x80000000: raise ValueError('Writable code section forbidden')
        virtual_size=prefix+s.Misc_VirtualSize
        struct.pack_into('<8sIIIIIIHHI',out,header+40*i,name,virtual_size,rva,size,offset,0,0,0,0,flags)
        end=rva+max(virtual_size,size)
        sections.append({'name':name.rstrip(b'\0').decode(),'va':hex(BASE+rva),'size':virtual_size,'raw_size':size,'flags':hex(flags)})
    struct.pack_into('<H',out,pe.FILE_HEADER.get_field_absolute_offset('NumberOfSections'),len(pe.sections)+count)
    struct.pack_into('<I',out,pe.OPTIONAL_HEADER.get_field_absolute_offset('SizeOfImage'),align(end,pe.OPTIONAL_HEADER.SectionAlignment))
    for field,mask in [('SizeOfCode',0x20),('SizeOfInitializedData',0x40),('SizeOfUninitializedData',0x80)]:
        addition=sum((s['size'] if mask==0x80 else s['raw_size']) for s in sections if int(s['flags'],16)&mask)
        struct.pack_into('<I',out,pe.OPTIONAL_HEADER.get_field_absolute_offset(field),getattr(pe.OPTIONAL_HEADER,field)+addition)
    changes=[]
    for name,(va,expected) in HOOKS.items():
        old=bytes.fromhex(expected);offset=pe.get_offset_from_rva(va-BASE)
        if out[offset:offset+len(old)]!=old: raise ValueError(f'Hook bytes changed at {va:x}')
        replacement=b'\xe9'+struct.pack('<i',exports[name]-va-5)+b'\x90'*(len(old)-5)
        out[offset:offset+len(old)]=replacement
        changes.append({'name':name,'va':hex(va),'target':hex(exports[name]),'before':old.hex(),'after':replacement.hex()})
    updated=pefile.PE(data=bytes(out))
    struct.pack_into('<I',out,updated.OPTIONAL_HEADER.get_field_absolute_offset('CheckSum'),updated.generate_checksum())
    return bytes(out), {'input_sha256':EXPECTED,'output_sha256':digest(out),'payload_sha256':digest(payload),
                       'sections':sections,'changes':changes,'scope':'Native item colours, descriptions and item stats, compact merchant prices with coin icons, base-stat comparisons and manual armour pinning.'}

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--client',type=Path,default=Path(r'C:\games\btnew\game1127.dll'))
    p.add_argument('--payload',type=Path,default=Path('_tmp/native-tooltip-build/payload.exe'))
    p.add_argument('--out',type=Path,default=Path('_tmp/native-tooltip-build/game1127.tooltips.dll'))
    p.add_argument('--install',action='store_true')
    args=p.parse_args(); original=args.client.read_bytes()
    original_hash=digest(original)
    baseline=args.client.with_name('game1127.pre-native-tooltips.'+EXPECTED[:12]+'.dll')
    source=original
    if original_hash in PREVIOUS_RELEASES:
        source=baseline.read_bytes()
        if digest(source)!=EXPECTED: raise ValueError('Original baseline backup checksum mismatch')
    data,report=build(source,args.payload.read_bytes())
    report['replaced_sha256']=original_hash
    if args.out.resolve()==args.client.resolve(): raise ValueError('Use --install to replace the client with backup')
    args.out.parent.mkdir(parents=True,exist_ok=True)
    args.out.write_bytes(data)
    report['candidate']=str(args.out.resolve())
    if args.install:
        if args.client.read_bytes()!=original: raise ValueError('Client changed during build')
        backup=args.client.with_name('game1127.pre-native-tooltips.'+original_hash[:12]+'.dll')
        if backup.exists():
            if digest(backup.read_bytes())!=original_hash: raise ValueError('Existing backup does not match')
        else:
            with backup.open('xb') as f:f.write(original)
        temporary=args.client.with_name('game1127.native-tooltips-install.tmp')
        with temporary.open('xb') as f:f.write(data)
        try:
            if digest(temporary.read_bytes())!=report['output_sha256']: raise ValueError('Staged patch checksum mismatch')
            if args.client.read_bytes()!=original: raise ValueError('Client changed before replacement')
            os.replace(temporary,args.client)
        finally:
            if temporary.exists():temporary.unlink()
        report['installed']=str(args.client)
        report['backup']=str(backup)
    args.out.with_suffix('.json').write_text(json.dumps(report,indent=2)+'\n')
    print(json.dumps(report,indent=2))
if __name__=='__main__':main()
