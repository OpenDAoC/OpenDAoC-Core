"""Validate a generated keep catalog's files, hashes and conservative swept door bounds.
Run after the exporter (which also invokes the actual server OBJ/BVH loader).
"""
import argparse, hashlib, json
from pathlib import Path


def validate(directory):
    root = Path(directory).resolve()
    manifest = json.loads((root / 'keep-catalog.json').read_text())
    assert manifest['Version'] == 1 and manifest['Complete']
    assert manifest['Coordinates'] == 'keep-local-xyz-swizzle-1/32'
    keys, files, vertices, errors = set(), {}, {}, []
    door_count = changed_doors = 0

    def mesh(name):
        if not name:
            return []
        path = (root / name).resolve()
        assert path.parent == root, name
        if name not in files:
            data = path.read_bytes()
            files[name] = hashlib.sha256(data).hexdigest()
            points = [tuple(map(float, line.split()[1:])) for line in data.decode().splitlines() if line.startswith('v ')]
            assert points, name
            vertices[name] = points
        return vertices[name]

    for entry in manifest['Templates']:
        key = (entry['Skin'], entry['Height'])
        assert key not in keys, key
        keys.add(key)
        if not entry['Supported']:
            errors.append({'key': key, 'error': entry['Error']})
            continue
        for state in ['Intact', 'Destroyed']:
            assert bool(entry[state + 'Mesh']) != bool(entry[state + 'Empty']), key
            mesh(entry[state + 'Mesh'])
        mesh(entry['ClimbMesh'])
        for door in entry['Doors']:
            door_count += 1
            bounds = door['SweptBounds']
            assert len(bounds) == 6 and all(bounds[i] < bounds[i+3] for i in range(3))
            closed = mesh(door['ClosedMesh'])
            opened = mesh(door['OpenMesh'])
            assert door['OpenSupported'] == bool(opened)
            for point in closed + opened:
                assert all(bounds[i] <= point[i] <= bounds[i+3] for i in range(3)), (key, door['Number'], point)
            if opened and closed != opened:
                changed_doors += 1
    return {'templates': len(keys), 'files': len(files), 'doorInstances': door_count,
            'doorsWithChangedOpenGeometry': changed_doors, 'unsupported': errors,
            'meshSha256': files, 'catalogSha256': hashlib.sha256((root/'keep-catalog.json').read_bytes()).hexdigest()}

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory')
    parser.add_argument('--report', required=True)
    args = parser.parse_args()
    report = validate(args.directory)
    Path(args.report).write_text(json.dumps(report, indent=2) + '\n')
    print(json.dumps({k:v for k,v in report.items() if k != 'meshSha256'}))
