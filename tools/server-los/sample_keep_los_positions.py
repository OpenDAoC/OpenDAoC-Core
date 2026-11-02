"""Deterministic keep-local LoS pairs from installed collision assets and a runtime inventory.

Surface support and headroom are geometric checks, not proof of gameplay reachability.
No client is queried. Inventory must contain cached runtime ground and effective states.
"""
from __future__ import annotations
import argparse, csv, hashlib, json, math
from collections import Counter
from functools import lru_cache
from pathlib import Path
import numpy as np
from sample_los_positions import Mesh


def field(obj, name, default=None):
    for key, value in obj.items():
        if key.lower() == name.lower():
            return value
    return default


def acceleration(triangles):
    mesh = Mesh.__new__(Mesh)
    mesh.triangles = np.asarray(triangles, dtype=np.float64)
    mesh.edge1 = mesh.triangles[:, 1] - mesh.triangles[:, 0]
    mesh.edge2 = mesh.triangles[:, 2] - mesh.triangles[:, 0]
    mesh.minimum = mesh.triangles.min(axis=1)
    mesh.maximum = mesh.triangles.max(axis=1)
    mesh.centers = mesh.triangles.mean(axis=1)
    mesh.nodes = []
    mesh._build(np.arange(len(triangles)))
    return mesh


def world_triangles(mesh, keep, component):
    # Same inverse pair as ServerLosKeepCatalog: native XY reflection plus heading.
    angle = math.radians(field(keep, 'Heading'))
    c, s = math.cos(angle), math.sin(angle)
    x, y = field(component, 'X') * 150, field(component, 'Y') * 150
    center = (field(keep, 'X') + c*x + s*y, field(keep, 'Y') + s*x - c*y)
    angle += math.radians(field(component, 'Heading') * 90)
    c, s = math.cos(angle), math.sin(angle)
    points = mesh.triangles.copy()
    xx, yy = points[:, :, 0].copy(), points[:, :, 2].copy()
    points[:, :, 0] = center[0] + c*xx + s*yy
    points[:, :, 2] = center[1] + s*xx - c*yy
    points[:, :, 1] += field(keep, 'GroundZ')
    return points


def supported_height(triangle, x, y):
    a, b, c = triangle
    e, f = b-a, c-a
    determinant = e[0]*f[2]-e[2]*f[0]
    if abs(determinant) < 1e-9:
        return None
    u = ((x-a[0])*f[2]-(y-a[2])*f[0])/determinant
    v = (e[0]*(y-a[2])-e[2]*(x-a[0]))/determinant
    if min(u, v, 1-u-v) < -1e-8:
        return None
    return a[1]+u*e[1]+v*f[1]


def candidates(scene, triangle_kinds, bounds, rng, count, eye, terrain):
    normal = np.cross(scene.edge1, scene.edge2)
    areas = np.linalg.norm(normal, axis=1)
    eligible = (normal[:, 1] >= areas*.85) & (areas > 1)
    # Sample keep surfaces separately so large terrain triangles cannot overwhelm them.
    pools = {name: np.flatnonzero(eligible & (triangle_kinds == kind)) for name, kind in [('exterior',0),('keep',1)]}
    found, seen = [], set()
    rejects = Counter()
    for name, indices in pools.items():
        if not len(indices):
            continue
        weights = areas[indices]/areas[indices].sum()
        limit = max(400, count*5)
        for _ in range(limit*25):
            face = int(rng.choice(indices, p=weights));u,v = rng.random(2)
            if u+v > 1: u,v = 1-u,1-v
            u,v = .1+.7*u,.1+.7*v
            point = scene.triangles[face,0]+u*scene.edge1[face]+v*scene.edge2[face]
            x,y = round(point[0]),round(point[2])
            if not(bounds[0]+32 <= x < bounds[2]-32 and bounds[1]+32 <= y < bounds[3]-32):
                rejects['zone_bounds']+=1;continue
            height = supported_height(scene.triangles[face],x,y)
            # A small supported footprint rejects posts, slivers and triangle edges.
            support = [supported_height(scene.triangles[face],x+dx,y+dy) for dx,dy in [(0,0),(8,0),(-8,0),(0,8),(0,-8)]]
            if height is None or any(z is None or abs(z-height)>12 for z in support):
                rejects['footprint']+=1;continue
            point = np.array([x,math.ceil(height)+2,y],dtype=float)
            floor=terrain.terrain_height(point)
            if floor is not None and point[1]<floor:
                rejects['below_terrain']+=1;continue
            if tuple(point) in seen:continue
            if scene.blocked(point,point+[0,96,0]):
                rejects['headroom']+=1;continue
            eyes=point+[0,eye,0]
            if any(scene.blocked(eyes,eyes+offset) for offset in ([16,0,0],[-16,0,0],[0,0,16],[0,0,-16])):
                rejects['eye_clearance']+=1;continue
            kind=name
            if name=='keep':
                kind='covered_keep_surface' if scene.blocked(point+[0,97,0],point+[0,600,0]) else 'open_keep_surface'
            found.append((point,kind));seen.add(tuple(point))
            if sum(k==name or name=='keep' and k!='exterior' for _,k in found)>=limit:break
    return found,dict(rejects)


def pairs(scene,pool,rng,count,eye):
    points=np.asarray([p for p,_ in pool]);labels=[k for _,k in pool]
    if len(pool)<count:raise ValueError(f'Only {len(pool)} supported candidate positions for {count} distinct sources')
    # Interleave categories, then seek both clear and blocked rays within each.
    groups=[list(rng.permutation([i for i,k in enumerate(labels) if k==name])) for name in sorted(set(labels))]
    order=[]
    while any(groups):
        for group in groups:
            if group:order.append(group.pop())
    chosen=[];counts=Counter();overflow=[]
    for source in order:
        distances=np.linalg.norm(points-points[source],axis=1)
        targets=np.flatnonzero((distances>=200)&(distances<=1700))
        first=None
        for target in rng.permutation(targets)[:30]:
            blocked=scene.blocked(points[source]+[0,eye,0],points[target]+[0,eye,0])
            pair=(source,int(target),bool(blocked));first=first or pair
            if counts[blocked] >= (count//2 if blocked else count-count//2):continue
            chosen.append(pair);counts[blocked]+=1;break
        else:
            if first:overflow.append(first)
        if len(chosen)==count:break
    used={s for s,_,_ in chosen}
    for pair in overflow:
        if len(chosen)==count:break
        if pair[0] not in used:chosen.append(pair);used.add(pair[0])
    if len(chosen)!=count:raise ValueError(f'Could only form {len(chosen)}/{count} pairs')
    return [(points[s],points[t],blocked,labels[s],labels[t]) for s,t,blocked in chosen]


HEADER=['keep_id','zone','region','index','source_x','source_y','source_z','target_x','target_y','target_z','observer_x','observer_y','observer_z']

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--inventory',type=Path,required=True)
    parser.add_argument('--mesh-directory',type=Path,required=True)
    parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--count',type=int,default=100)
    parser.add_argument('--seed',type=int,default=20261102)
    parser.add_argument('--eye',type=int,default=60)
    args=parser.parse_args()
    if args.count<100:raise ValueError('At least100 pairs per keep are required')
    if args.output.exists():raise FileExistsError(args.output)
    root=args.mesh_directory;inventory=json.loads(args.inventory.read_text(encoding='utf-8-sig'))
    keeps=inventory if isinstance(inventory,list) else field(inventory,'Keeps')
    catalog=json.loads((root/'keep-catalog.json').read_text())
    templates={(t['Skin'],t['Height']):t for t in catalog['Templates']}
    hashes={}
    def hashed_mesh(name):
        hashes[name]=hashlib.sha256((root/name).read_bytes()).hexdigest()
        return Mesh(root/name)
    @lru_cache(maxsize=100)
    def local_mesh(name):return hashed_mesh(name)
    @lru_cache(maxsize=1)
    def zone_mesh(zone):
        manifest=json.loads((root/f'zone{zone:03}.json').read_text())
        if not manifest['Complete']:raise ValueError('Incomplete zone')
        return hashed_mesh(manifest['StaticMesh'])
    results=[];rows=[]
    for keep in sorted(keeps,key=lambda k:(field(k,'ZoneId'),field(k,'KeepId'))):
        kid=field(keep,'KeepId');zone=field(keep,'ZoneId');result={'KeepId':kid,'ZoneId':zone}
        try:
            if field(keep,'Supported') is not True:raise ValueError('Runtime inventory marks keep unsupported')
            if field(keep,'GroundZ') is None:raise ValueError('Missing cached runtime ground')
            b=field(keep,'ZoneBounds');bounds=[field(b,k) for k in ['MinX','MinY','MaxX','MaxY']]
            zmesh=zone_mesh(zone);center=np.array([field(keep,'X'),field(keep,'Y')])
            near=np.linalg.norm(zmesh.centers[:,[0,2]]-center,axis=1)<=3000
            terrain_faces=np.zeros(len(zmesh.triangles),dtype=bool)
            for faces in zmesh.terrain_cells.values():terrain_faces[faces]=True
            pieces=[zmesh.triangles[near]];kinds=[np.where(terrain_faces[near],0,-1).astype(np.int8)]
            for component in field(keep,'Components',[]):
                template=templates[(field(component,'Skin'),field(component,'Height'))]
                if not template['Supported']:raise ValueError('Unsupported component template')
                state='Destroyed' if field(component,'Destroyed',False) else 'Intact';meshes=[]
                if template[state+'Mesh']:meshes.append(template[state+'Mesh'])
                elif not template[state+'Empty']:raise ValueError('Missing component state')
                if field(component,'Climbing',False):
                    if not template['ClimbSupported']:raise ValueError('Unsupported climbing state')
                    if template['ClimbMesh']:meshes.append(template['ClimbMesh'])
                doors={field(d,'Number'):d for d in field(component,'Doors',[])}
                for door in template['Doors']:
                    if not door.get(state+'Present',True):continue
                    live=doors.get(door['Number'])
                    if live is None:raise ValueError('Missing runtime door state')
                    if field(live,'Open',False):
                        if not door['OpenSupported']:raise ValueError('Unsupported open door')
                        meshes.append(door['OpenMesh'])
                    else:meshes.append(door['ClosedMesh'])
                for name in meshes:
                    tri=world_triangles(local_mesh(name),keep,component);pieces.append(tri);kinds.append(np.ones(len(tri),dtype=np.int8))
            scene=acceleration(np.concatenate(pieces));rng=np.random.default_rng(np.random.SeedSequence([args.seed,kid]))
            pool,rejected=candidates(scene,np.concatenate(kinds),bounds,rng,args.count,args.eye,zmesh)
            exterior=[p for p,kind in pool if kind=='exterior']
            exterior.sort(key=lambda p:np.linalg.norm(p[[0,2]]-center))
            observer=next((p for p in exterior if not scene.blocked(p+[0,97,0],np.array([p[0],scene.maximum[:,1].max()+128,p[2]]))),None)
            if observer is None:raise ValueError('No exterior observer with open sky')
            pool=[(p,k) for p,k in pool if np.linalg.norm(p[[0,2]]-observer[[0,2]])<=2500 and abs(p[1]-observer[1])<=1500]
            selected=pairs(scene,pool,rng,args.count,args.eye)
            details=[];keep_rows=[]
            for index,(source,target,blocked,sk,tk) in enumerate(selected,1):
                keep_rows.append([kid,zone,field(keep,'RegionId'),index,int(source[0]),int(source[2]),int(source[1]),int(target[0]),int(target[2]),int(target[1]),int(observer[0]),int(observer[2]),int(observer[1])])
                details.append({'index':index,'sourceKind':sk,'targetKind':tk,'offlineBlocked':blocked})
            rows.extend(keep_rows)
            args.output.parent.mkdir(parents=True,exist_ok=True)
            with args.output.with_name(args.output.stem+f'-keep{kid:03}.csv').open('w',newline='') as stream:
                writer=csv.writer(stream);writer.writerow(HEADER);writer.writerows(keep_rows)
            result.update(Observer=[int(observer[0]),int(observer[2]),int(observer[1])],Status='sampled',Pairs=len(selected),Candidates=len(pool),CandidateKinds=dict(Counter(k for _,k in pool)),Rejected=rejected,Samples=details)
        except Exception as error:result.update(Status='unsupported',Error=str(error))
        results.append(result);print(json.dumps({k:v for k,v in result.items() if k not in ['Samples','Rejected']}),flush=True)
    args.output.parent.mkdir(parents=True,exist_ok=True)
    with args.output.open('w',newline='') as stream:
        writer=csv.writer(stream);writer.writerow(HEADER);writer.writerows(rows)
    report={'Seed':args.seed,'EyeOffset':args.eye,'InventorySha256':hashlib.sha256(args.inventory.read_bytes()).hexdigest(),'CatalogSha256':hashlib.sha256((root/'keep-catalog.json').read_bytes()).hexdigest(),'MeshSha256':hashes,'Limitations':['Support/headroom/eye clearance do not certify gameplay reachability.','Offline mesh predictions are not actual client comparisons.','100 distinct source positions per supported keep; unsupported keeps remain explicit.','Sampled runtime states are a snapshot, not all destruction/door combinations.'],'Keeps':results}
    args.output.with_suffix('.json').write_text(json.dumps(report,indent=2)+'\n')
    if any(r['Status']!='sampled' for r in results):raise SystemExit(2)

if __name__=='__main__':main()
