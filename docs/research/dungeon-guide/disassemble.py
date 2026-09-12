import pathlib,pefile,struct
from capstone import Cs,CS_ARCH_X86,CS_MODE_32
p=pathlib.Path(r'C:\games\btnew\game1127.dll');d=p.read_bytes();pe=pefile.PE(data=d);base=pe.OPTIONAL_HEADER.ImageBase
md=Cs(CS_ARCH_X86,CS_MODE_32)
ranges=[(0x54e249,0x54e7a2),(0x54bbbd,0x54c039),(0x54c039,0x54cba2),(0x54d2c1,0x54e249),(0x4913d0,0x491450),(0x495d00,0x496350),(0x455220,0x455290),(0x45624c,0x45627b),(0x463698,0x463830)]
out=[]
for a,b in ranges:
 off=pe.get_offset_from_rva(a-base)
 out.append(f'\nRANGE {a:x}-{b:x} (linear disassembly; inspect entry boundaries)')
 for i in md.disasm(d[off:off+b-a],a):
  note=''
  for token in i.op_str.replace(',',' ').split():
   try:v=int(token,16)
   except:continue
   if 0x900000<=v<0x99c000:
    try:
     o=pe.get_offset_from_rva(v-base);s=d[o:o+160].split(b'\0')[0]
     if s and all(32<=x<127 for x in s):note+=' ; '+s.decode()
    except:pass
  out.append(f'{i.address:08x} {i.mnemonic:8s} {i.op_str}{note}')
pathlib.Path(__file__).with_name('evidence').joinpath('dungeon-disassembly.txt').write_text('\n'.join(line.rstrip() for line in out))
print('Saved',len(out),'lines')
