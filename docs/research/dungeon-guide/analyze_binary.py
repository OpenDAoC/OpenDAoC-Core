import pathlib,re,json,hashlib,struct
import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_32
root=pathlib.Path(__file__).parent
(root/"evidence").mkdir(exist_ok=True)
p=pathlib.Path(r'C:\games\btnew\game1127.dll'); data=p.read_bytes(); pe=pefile.PE(data=data); base=pe.OPTIONAL_HEADER.ImageBase
report={'path':str(p),'sha256':hashlib.sha256(data).hexdigest(),'size':len(data),'image_base':hex(base),'machine':hex(pe.FILE_HEADER.Machine),'timestamp':pe.FILE_HEADER.TimeDateStamp,'sections':[{'name':s.Name.rstrip(b'\0').decode(),'rva':hex(s.VirtualAddress),'size':s.Misc_VirtualSize} for s in pe.sections]}
strings=[]
for m in re.finditer(rb'[\x20-\x7e]{4,}',data):
 s=m.group().decode()
 if re.search(r'dungeon|\.place|\.chunk|\.prop|portal|dnifs|zonejump|sector\.dat|zones\.dat|pickee|collidee|Gamebryo|NetImmerse',s,re.I):
  try: va=base+pe.get_rva_from_offset(m.start())
  except: continue
  refs=[]; target=struct.pack('<I',va)
  for sec in pe.sections:
   if not sec.Characteristics & 0x20000000: continue
   sd=sec.get_data(); start=0
   while (j:=sd.find(target,start))>=0:
    refs.append(base+sec.VirtualAddress+j); start=j+1
  strings.append({'string':s,'offset':hex(m.start()),'va':hex(va),'possible_code_refs':[hex(x) for x in refs]})
report['strings']=strings
(root/'evidence/binary.json').write_text(json.dumps(report,indent=2))
md=Cs(CS_ARCH_X86,CS_MODE_32)
out=[]
for s in strings:
 if not re.search(r'\.place|\.chunk|\.prop|portals\.csv|dungeon\.water|Dnifs|zones\.dat',s['string'],re.I):continue
 out.append('\nSTRING '+s['string']+' VA '+s['va'])
 for h in s['possible_code_refs']:
  va=int(h,16); rva=va-base; off=pe.get_offset_from_rva(rva)
  # nearby instructions are context; start may be mid-instruction, so callers must inspect boundaries.
  out.append('REFERENCE '+h)
  for i in md.disasm(data[max(0,off-24):off+180],va-24):out.append(f'{i.address:08x}  {i.mnemonic:8s} {i.op_str}')
(root/'evidence/binary-xrefs.txt').write_text('\n'.join(out))
print(json.dumps(report,indent=2))
