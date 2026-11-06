"""Audit grids against DAT images and CSV-first sector metadata, without mutating assets."""
import argparse, configparser, concurrent.futures, hashlib, json, os, subprocess
from pathlib import Path
from PIL import Image

p=argparse.ArgumentParser();p.add_argument('--client',required=True);p.add_argument('--installed',required=True);p.add_argument('--tiny-mpk',required=True);p.add_argument('--output',required=True);a=p.parse_args()
client=Path(a.client);installed=Path(a.installed);out=Path(a.output);out.mkdir(parents=True,exist_ok=False)
env=dict(os.environ,DOTNET_ROLL_FORWARD='LatestMajor')
def extract(archive,dest,names):
 r=subprocess.run(['dotnet',a.tiny_mpk,'extract',str(archive),*names,'-o',str(dest)],capture_output=True,text=True,env=env)
 if r.returncode:raise RuntimeError(r.stderr[-1000:])
 return {f.name.lower():f for f in dest.iterdir() if f.is_file()}
def ini(path):
 c=configparser.ConfigParser(strict=False,interpolation=None);c.read_string('\n'.join(line for line in path.read_text(encoding='utf-8-sig').splitlines() if line.strip().startswith('[') or ('=' in line and line.split('=',1)[0].strip())));return c
extract(client/'zones/zones.mpk',out/'registry',['zones.dat']);registry=ini(out/'registry/zones.dat')
entries=[]
for path in sorted(installed.glob('zone*.json')):
 m=json.loads(path.read_text());ground=m.get('Grounding');entries.append((m,path,json.loads((installed/ground).read_text()) if ground else None))
def work(entry):
 m,path,old=entry;zone=m['ZoneId'];result={'ZoneId':zone,'OldManifestSha256':hashlib.sha256(path.read_bytes()).hexdigest()}
 if old is None:return result|{'TerrainAudit':'not-outdoor'}
 try:
  z=registry[f'zone{zone:03}'];region=registry[f"region{int(z['region']):03}"];addon=next((k for k in ['phousing','frontiers','tutorial'] if k in region),'')
  folders=list(dict.fromkeys(['newtowns',addon,'']));names=['terrain.pcx','offset.pcx','water.pcx','sector.dat'];selected={};archives=[]
  for folder in folders:
   archive=client/folder/'zones'/f'zone{zone:03}'/f'dat{zone:03}.mpk'
   if not archive.exists():continue
   dest=out/f'zone{zone:03}'/(folder or 'base');files=extract(archive,dest,names);archives.append({'path':str(archive),'sha256':hashlib.sha256(archive.read_bytes()).hexdigest()})
   for name in names:
    if name not in selected and name in files:selected[name]=files[name]
   if len(selected)==4:break
  if len(selected)!=4:raise ValueError('Missing DAT payloads '+str(set(names)-selected.keys()))
  # Native 455093 overlays CSV sector.dat after loading DAT terrain images.
  sector_archive=None
  for folder in folders:
   found=False
   for container in ['csv','dat']:
    archive=client/folder/'zones'/f'zone{zone:03}'/f'{container}{zone:03}.mpk'
    if not archive.exists():continue
    if container=='csv' and archive.stat().st_size==0:continue
    files=extract(archive,out/f'zone{zone:03}'/f'sector-{folder or "base"}-{container}',[])
    if 'sector.dat' in files:
     selected['sector.dat']=files['sector.dat'];sector_archive={'path':str(archive),'sha256':hashlib.sha256(archive.read_bytes()).hexdigest()};found=True;break
   if found:break
  sector=ini(selected['sector.dat']);scale=int(sector['terrain']['scalefactor']);offset=int(sector['terrain']['offsetfactor'])
  terrain=list(Image.open(selected['terrain.pcx']).getdata());off=list(Image.open(selected['offset.pcx']).getdata());water=list(Image.open(selected['water.pcx']).getdata())
  heights=[x*scale+y*offset for x,y in zip(terrain,off)];levels=[int(sector.get(f'river{i:02}','height',fallback='0') or 0) for i in range(15)];waters=[levels[x] if x<15 else 0 for x in water]
  assert len(heights)==len(waters)==65536
  dh=sum(x!=y for x,y in zip(heights,old['Heights']));dw=sum(x!=y for x,y in zip(waters,old['WaterHeights']))
  return result|{'TerrainAudit':'affected' if dh or dw else 'unchanged','ChangedHeightCells':dh,'ChangedWaterCells':dw,'MaximumHeightDelta':max(abs(x-y) for x,y in zip(heights,old['Heights'])),'DATArchives':archives,'SectorArchive':sector_archive,'PayloadHashes':{k:hashlib.sha256(v.read_bytes()).hexdigest() for k,v in selected.items()}}
 except Exception as e:return result|{'TerrainAudit':'error','Error':str(e)}
with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:results=list(pool.map(work,entries))
(out/'audit.json').write_text(json.dumps(results,indent=2)+'\n')
print(json.dumps({'zones':len(results),'affected':[r['ZoneId'] for r in results if r['TerrainAudit']=='affected'],'unchanged':sum(r['TerrainAudit']=='unchanged' for r in results),'interiors':sum(r['TerrainAudit']=='not-outdoor' for r in results),'errors':[r for r in results if r['TerrainAudit']=='error']}))
