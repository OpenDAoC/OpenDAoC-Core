import pathlib,sys,time,csv,json,numpy as np
time.clock=time.perf_counter
sys.path.insert(0,r'C:\Users\joshg\AppData\Roaming\Blender Foundation\Blender\3.5\scripts\addons\io_scene_niftools\dependencies')
from pyffi.formats.nif import NifFormat as N
ev=pathlib.Path(__file__).parent/'evidence';models=[]
for name in (ev/'zone125/dungeon.chunk').read_text().splitlines():
 d=N.Data()
 with (ev/'models'/name).open('rb') as f:d.read(f)
 portals={}
 for b in d.get_global_iterator():
  if isinstance(b,N.NiNode) and b.name.lower().startswith(b'portal'):
   verts=[]
   for c in b.get_global_iterator():
    if isinstance(c,N.NiTriBasedGeom) and c.data:
     m=c.get_transform(relative_to=d.roots[0]);verts.extend(list((v*m).as_tuple()) for v in c.data.vertices)
   portals[int(b.name[6:8])]=np.array(verts)
 models.append(portals)
rows=[list(map(float,r)) for r in csv.reader((ev/'zone125/dungeon.place').read_text().splitlines())]
links=[list(map(int,r)) for r in csv.reader((ev/'zone125/portals.csv').read_text().splitlines()[1:])]
def rotate(r,sign):
 a=r[4]*sign;v=np.array(r[5:8]);v=v/np.linalg.norm(v);x,y,z=v;k=np.array([[0,-z,y],[z,0,-x],[-y,x,0]])
 return np.eye(3)+np.sin(a)*k+(1-np.cos(a))*(k@k)
result={}
for sign in (1,-1):
 world=[]
 for r in rows:world.append({p:v@rotate(r,sign).T+np.array(r[1:4]) for p,v in models[int(r[0])].items()})
 errors=[];missing=[]
 for a,b,c,d in links:
  if b not in world[a] or d not in world[c]:missing.append([a,b,c,d]);continue
  errors.append(float(np.linalg.norm(world[a][b].mean(axis=0)-world[c][d].mean(axis=0))))
 result[str(sign)]={'missing_nodes':missing,'centroid_gap_median':float(np.median(errors)),'centroid_gap_max':max(errors),'centroid_gap_p95':float(np.quantile(errors,.95)),'gaps_over_10':sum(e>10 for e in errors)}
result['reciprocal_missing']=sum([c,d,a,b] not in links for a,b,c,d in links)
(ev/'portal-audit.json').write_text(json.dumps(result,indent=2));print(json.dumps(result,indent=2))
