"""Validate extracted classic dungeon text payloads; never opens MPK/NPK archives."""
import argparse,csv,math,pathlib,json
def validate(folder):
 errors=[];warnings=[]
 def read(name,required=True):
  path=next((p for p in folder.iterdir() if p.name.lower()==name.lower()),None)
  if path is None:
   if required:errors.append('Missing '+name)
   return []
  lines=path.read_text(encoding='ascii').splitlines()
  if any(not s.strip() for s in lines):warnings.append(name+': blank records; remove before export to keep row IDs stable')
  return [s for s in lines if s.strip() and not s.startswith(';')]
 chunks=read('dungeon.chunk');places=list(csv.reader(read('dungeon.place')))
 if not chunks:errors.append('Empty chunk catalog')
 if not places:errors.append('Empty placement list')
 for kind,rows in [('place',places),('prop',list(csv.reader(read('dungeon.prop',False))))]:
  for i,r in enumerate(rows):
   try:
    if len(r)<(8 if kind=='place' else 10):raise ValueError('too few columns')
    model=int(r[0]);nums=list(map(float,r[1:8]))
    if not 0<=model<len(chunks):raise ValueError('chunk index out of range')
    if not all(math.isfinite(x) for x in nums):raise ValueError('non-finite number')
    norm=math.sqrt(sum(x*x for x in nums[4:7]))
    if abs(nums[3])>1e-8 and norm<1e-8:raise ValueError('nonzero rotation with zero axis')
    if abs(norm-1)>0.01:warnings.append(f'{kind} {i}: non-unit axis {norm}')
    if kind=='prop' and not 0<=int(r[9])<len(places):raise ValueError('parent placement index out of range')
   except ValueError as ex:errors.append(f'{kind} {i}: {ex}')
 lines=read('portals.csv');links=[]
 if lines:
  try:
   count=int(lines[0]);links=[tuple(map(int,r)) for r in csv.reader(lines[1:])]
   if count!=len(links):errors.append('Portal header count mismatch')
   for i,r in enumerate(links):
    if len(r)!=4:errors.append(f'portal {i}: expected four donor-format columns');continue
    a,b,c,d=r
    if not 0<=a<len(places) or not 0<=c<len(places):errors.append(f'portal {i}: placement index out of range')
    if b<1 or d<1:errors.append(f'portal {i}: portal suffix must be positive')
   linkset=set(links)
   missing=sum((r[2],r[3],r[0],r[1]) not in linkset for r in links if len(r)==4)
   if missing:warnings.append(f'{missing} portal rows lack reciprocal records')
  except ValueError as ex:errors.append('Portal format: '+str(ex))
 return {'folder':str(folder),'chunks':len(chunks),'placements':len(places),'portals':len(links),'errors':errors,'warnings':warnings,'scope':'Text structure only; does not validate NIF compatibility, portal geometry, collision, client load, or server data.'}
if __name__=='__main__':
 p=argparse.ArgumentParser();p.add_argument('folder',type=pathlib.Path);a=p.parse_args();r=validate(a.folder);print(json.dumps(r,indent=2));raise SystemExit(bool(r['errors']))
