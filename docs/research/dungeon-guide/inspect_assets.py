import pathlib,subprocess,sys,time,json,csv,collections,hashlib
time.clock=time.perf_counter
sys.path.insert(0,r'C:\Users\joshg\AppData\Roaming\Blender Foundation\Blender\3.5\scripts\addons\io_scene_niftools\dependencies')
from pyffi.formats.nif import NifFormat as N
root=pathlib.Path(__file__).parent; ev=root/'evidence'; client=pathlib.Path(r'C:\games\btnew')
mpk=r'D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll'
summary={};models=[]
for zone in (125,127):
 folder=ev/f'zone{zone}'; chunks=(folder/'dungeon.chunk').read_text().splitlines()
 rows=list(csv.reader((folder/'dungeon.place').read_text().splitlines()))
 ports=(folder/'portals.csv').read_text().splitlines(); pr=[list(map(int,r)) for r in csv.reader(ports[1:])]
 summary[str(zone)]={'chunks':len(chunks),'placements':len(rows),'place_column_counts':dict(collections.Counter(map(len,rows))),'portals_header':ports[0],'portal_records':len(pr),'reciprocal_missing':sum(1 for a,b,c,d in pr if [c,d,a,b] not in pr),'prop_bytes':(folder/'dungeon.prop').stat().st_size,'payloads':{p.name:{'size':p.stat().st_size,'sha256':hashlib.sha256(p.read_bytes()).hexdigest()} for p in folder.iterdir() if p.is_file()}}
 if zone!=125:continue
 for chunk in chunks:
  archive=client/'zones/Dnifs'/pathlib.Path(chunk).with_suffix('.npk')
  subprocess.run(['dotnet',mpk,'extract',str(archive),'-o',str(ev/'models')],check=True,stdout=subprocess.DEVNULL)
  f=ev/'models'/chunk;data=N.Data()
  with f.open('rb') as h:data.read(h)
  nodes=[];tex=[]
  for b in data.get_global_iterator():
   if isinstance(b,N.NiSourceTexture):tex.append(b.file_name.decode(errors='replace'))
   if isinstance(b,N.NiAVObject):
    row={'type':type(b).__name__,'name':b.name.decode(errors='replace'),'flags':int(b.flags),'translation':list(b.translation.as_tuple()),'scale':b.scale}
    if isinstance(b,N.NiTriBasedGeom) and b.data:
     row['vertices']=len(b.data.vertices);row['triangles']=len(b.data.get_triangles())
    if b.name.lower().startswith(b'portal') and isinstance(b,N.NiTriBasedGeom) and b.data:
     mat=b.get_transform(relative_to=data.roots[0]);row['root_vertices']=[list((v*mat).as_tuple()) for v in b.data.vertices]
    nodes.append(row)
  models.append({'file':chunk,'version':hex(data.version),'roots':[x.name.decode(errors='replace') for x in data.roots],'nodes':nodes,'textures':tex})
(ev/'asset-summary.json').write_text(json.dumps(summary,indent=2));(ev/'nif-nodes.json').write_text(json.dumps(models,indent=2))
print(json.dumps(summary,indent=2));print(json.dumps(models[0],indent=2))
