"""Passive, binary-verified native proxy readiness gate for the keep parity tour.

Only ReadProcessMemory is used by the endpoint helper; pointer decoding executes
in a local emulator. An ACK certifies one snapshot, not reachability or future
scene stability. No client LoS call, movement, injection, or memory write occurs.
"""
import argparse
import base64
import csv
import hashlib
import io
import json
import math
import os
from pathlib import Path
import subprocess
import sys
import time
from datetime import datetime, timezone


def atomic_write(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_suffix(path.suffix + '.tmp')
    temporary.write_text(text, encoding='utf-8')
    os.replace(temporary, path)


def manifest(raw):
    rows = list(csv.DictReader(io.StringIO(raw.decode('utf-8-sig'))))
    if len(rows) != 100:
        raise ValueError(f'Expected 100 complete rows, got {len(rows)}')
    if len({(r['batch_id'], r['keep_id'], r['zone']) for r in rows}) != 1 or not rows[0]['batch_id']:
        raise ValueError('Mixed or absent batch identity')
    expected = {}
    for row in rows:
        if (int(row['model']), int(row['size']), int(row['nominal_eye'])) != (920, 50, 60):
            raise ValueError('Only model920 size50 eye60 is verified by this gate')
        for end in ('source', 'target'):
            oid = int(row[end + '_id'])
            if not 0 < oid < 65536 or oid in expected:
                raise ValueError('Invalid or duplicate proxy ID')
            expected[oid] = [int(row[end + '_' + axis]) for axis in 'xyz']
    return rows[0], expected


def discover_client():
    command = "Get-CimInstance Win32_Process -Filter \"Name='game1127.dll'\" | Select-Object ProcessId,ExecutablePath | ConvertTo-Json -Compress"
    result = subprocess.run(['powershell', '-NoProfile', '-Command', command], capture_output=True, text=True, timeout=10, check=True)
    clients = json.loads(result.stdout) if result.stdout.strip() else []
    if isinstance(clients, dict):
        clients = [clients]
    if len(clients) != 1 or not clients[0].get('ExecutablePath'):
        raise ValueError(f'Expected one readable client process, got {len(clients)}')
    return clients[0]


def audit(snapshot, expected, origin, tolerance):
    by_id = {}
    errors = []
    for entity in snapshot['entities']:
        oid = entity['object_id']
        if oid in by_id:
            errors.append(f'Duplicate native ID {oid}')
        by_id[oid] = entity
    deltas = []
    for oid, requested in expected.items():
        entity = by_id.get(oid)
        if entity is None:
            errors.append(f'Missing {oid}')
            continue
        p = entity.get('native_visual_xyz')
        if entity['visual_handle'] <= 0 or int(entity['visual_root'], 16) == 0 or p is None or not all(math.isfinite(v) for v in p):
            errors.append(f'Invalid visual {oid}')
            continue
        actual = [p[0] + origin[0], p[1] + origin[1], -p[2]]
        delta = [actual[i] - requested[i] for i in range(3)]
        deltas.append(dict(object_id=oid, requested=requested, actual=actual, delta=delta))
        if any(abs(delta[i]) > tolerance[i] for i in range(3)):
            errors.append(f'Position differs {oid}: {delta}')
        if (entity.get('model', -1) & 0x3fff) != 920 or entity['tall'] != 75 or entity['eye_offset'] != 60 or not entity['flying']:
            errors.append(f'Unexpected model/height/flying {oid}')
    if snapshot['world_mode'] != 1:
        errors.append('Client not in outdoor world mode')
    return errors, deltas


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--manifest', type=Path, default=Path('C:/Temp/keep-parity-proxies.csv'))
    parser.add_argument('--ack', type=Path, default=Path('C:/Temp/keep-parity-native-ready.txt'))
    parser.add_argument('--evidence', type=Path, default=Path('C:/Temp/keep-parity-native-audit'))
    parser.add_argument('--collision', type=Path, default=Path(__file__).resolve().parents[2] / 'Debug/collision')
    parser.add_argument('--max-seconds', type=float, default=21600)
    parser.add_argument('--once', action='store_true')
    args = parser.parse_args()
    helper = Path(__file__).with_name('read_client_los_endpoints.py')
    start = time.monotonic()
    completed = None
    previous_status = None
    while time.monotonic() - start < args.max_seconds:
        digest = None
        try:
            raw = args.manifest.read_bytes()
            digest = hashlib.sha256(raw).hexdigest().upper()
            if digest == completed:
                if args.once:
                    return 0
                time.sleep(.5)
                continue
            # A new batch cannot inherit a prior successful acknowledgment.
            args.ack.unlink(missing_ok=True)
            row, expected = manifest(raw)
            ground = json.loads((args.collision / f"grounding-{int(row['zone']):03}.json").read_text(encoding='utf-8-sig'))
            client = discover_client()
            result = subprocess.run([sys.executable, str(helper), '--pid', str(client['ProcessId']), '--binary', client['ExecutablePath'], '--ids', *map(str, expected)], capture_output=True, text=True, timeout=20)
            if result.returncode:
                raise RuntimeError('Endpoint read failed: ' + result.stderr[-400:].strip())
            snapshot = json.loads(result.stdout)
            errors, deltas = audit(snapshot, expected, [ground['OriginX'], ground['OriginY']], [8, 8, 128])
            if args.manifest.read_bytes() != raw:
                raise RuntimeError('Manifest changed during read')
            report = dict(batch_id=row['batch_id'], keep_id=int(row['keep_id']), manifest_sha256=digest,
                          run_input=row['runid'], manifest_base64=base64.b64encode(raw).decode('ascii'),
                          utc=datetime.now(timezone.utc).isoformat(), ready=not errors,
                          expected_ids=len(expected), tolerance_world_units=[8, 8, 128],
                          zone=int(row['zone']), region=int(row['region']),
                          native_to_world_origin=[ground['OriginX'], ground['OriginY']],
                          errors=errors, endpoint_deltas=deltas, native=snapshot)
            atomic_write(args.evidence / f"keep{int(row['keep_id']):03}-{digest}.json", json.dumps(report, indent=2))
            if errors:
                status = (digest, f'Waiting: {len(errors)} readiness failures; {errors[0]}')
            else:
                atomic_write(args.ack, digest)
                completed = digest
                status = (digest, f"READY keep {row['keep_id']}: all {len(expected)} native endpoints verified")
        except (OSError, ValueError, KeyError, RuntimeError, subprocess.SubprocessError) as exc:
            status = (digest, str(exc))
        if status != previous_status:
            print(datetime.now(timezone.utc).isoformat(), digest or '-', status[1], flush=True)
            previous_status = status
        if args.once:
            return 0 if completed == digest and digest else 1
        time.sleep(.5)
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
