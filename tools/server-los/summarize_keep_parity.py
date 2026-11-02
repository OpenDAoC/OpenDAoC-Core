"""Strict offline accounting of actual keep-client LoS replies (no client/server access).

Incomplete tours are valid reports, never implied successes. Invalid/mismatched
rows fail validation. Multiple --input paths can combine separately saved legs.
"""
from __future__ import annotations
import argparse
import csv
import hashlib
import json
import math
import re
import os
import base64
import io
from datetime import datetime
from collections import Counter, defaultdict
from pathlib import Path

COORDS = ('zone', 'region', 'source_x', 'source_y', 'source_z', 'target_x', 'target_y', 'target_z')
KEY = ('keep_id', 'index')
KNOWN_STATUS = {'Completed', 'TimedOut', 'Cancelled', 'Aborted'}


def read_csv(path):
    with Path(path).open(encoding='utf-8-sig', newline='') as stream:
        return list(csv.DictReader(stream))


def integer(row, name):
    try:
        return int(row[name])
    except (KeyError, TypeError, ValueError) as error:
        raise ValueError(f'Invalid integer {name}: {row.get(name)!r}') from error


def boolean(value, *, optional=False):
    if optional and value in ('', None):
        return None
    if value == 'True':
        return True
    if value == 'False':
        return False
    raise ValueError(f'Invalid raw Boolean: {value!r}; expected True/False')


def summarize(samples, results, metadata):
    expected = {}
    sources = defaultdict(set)
    for row in samples:
        key = tuple(integer(row, name) for name in KEY)
        if key in expected:
            raise ValueError(f'Duplicate sample key {key}')
        values = {name: integer(row, name) for name in COORDS}
        source = tuple(values[name] for name in ('source_x', 'source_y', 'source_z'))
        if source in sources[key[0]]:
            raise ValueError(f'Duplicate source position for keep {key[0]}: {source}')
        sources[key[0]].add(source)
        expected[key] = values
    if not expected:
        raise ValueError('No requested samples')
    completed = {}
    statuses = Counter()
    attempts = Counter()
    used_pairs = set()
    mismatches = []
    for row in results:
        key = tuple(integer(row, name) for name in KEY)
        if key not in expected:
            raise ValueError(f'Result has unknown sample key {key}')
        for name in COORDS:
            if integer(row, name) != expected[key][name]:
                raise ValueError(f'Result coordinates differ from sample {key}, field {name}')
        status = row.get('status')
        if status not in KNOWN_STATUS:
            raise ValueError(f'Unknown result status {status!r} for {key}')
        server = boolean(row.get('server_los'), optional=status != 'Completed')
        client = boolean(row.get('client_los'), optional=status != 'Completed')
        if status != 'Completed' and client is not None:
            raise ValueError(f'Noncompleted result unexpectedly has client answer: {key}')
        statuses[status] += 1
        attempts[key] += 1
        if status != 'Completed':
            continue
        if key in completed:
            raise ValueError(f'Duplicate completed sample {key}')
        source_id, target_id = integer(row, 'source_id'), integer(row, 'target_id')
        if not 0 < source_id < 65536 or not 0 < target_id < 65536 or source_id == target_id:
            raise ValueError(f'Invalid completed endpoint IDs for {key}')
        pair = (source_id, target_id)
        if pair in used_pairs:
            raise ValueError(f'Reused completed object-ID pair {pair}')
        used_pairs.add(pair)
        if integer(row, 'model') != 920 or integer(row, 'size') != 50 or integer(row, 'eye_height') != 60:
            raise ValueError(f'Unexpected endpoint model/size/eye policy for {key}')
        if integer(row, 'elapsed_ms') < 0:
            raise ValueError(f'Negative elapsed time for {key}')
        category = 'match' if server == client else ('false_clear' if server else 'false_block')
        completed[key] = category
        if category != 'match':
            mismatches.append(dict(keep_id=key[0], index=key[1], **expected[key],
                category=category, server_los=server, client_los=client,
                source_id=source_id, target_id=target_id, model=920, size=50, eye_height=60,
                elapsed_ms=integer(row, 'elapsed_ms'), utc=row.get('utc'),
                result_file=row.get('_file'), result_line=row.get('_line')))
    metadata_keeps = metadata.get('Keeps', [])
    if not isinstance(metadata_keeps, list):
        raise ValueError('Metadata Keeps must be an array')
    by_id = {}
    for item in metadata_keeps:
        kid = int(item['KeepId'])
        if kid in by_id:
            raise ValueError(f'Duplicate metadata keep {kid}')
        by_id[kid] = item
    unsupported = [dict(keep_id=kid, zone=value.get('ZoneId'), reason=value.get('Error', 'Unspecified'))
                   for kid, value in sorted(by_id.items()) if value.get('Status') != 'sampled']
    for kid, _ in expected:
        if kid not in by_id or by_id[kid].get('Status') != 'sampled':
            raise ValueError(f'Samples include keep {kid} absent from sampled metadata')
    keeps = []
    for kid in sorted(set(sources) | {kid for kid, value in by_id.items() if value.get('Status') == 'sampled'}):
        keys = {key for key in expected if key[0] == kid}
        counts = Counter(completed[key] for key in keys if key in completed)
        done = sum(counts.values())
        unattempted = sum(key not in attempts for key in keys)
        unresolved = sum(key in attempts and key not in completed for key in keys)
        metadata_count = int(by_id[kid].get('Pairs', 0))
        keeps.append(dict(keep_id=kid, zone=by_id[kid].get('ZoneId'), requested=len(keys),
            distinct_sources=len(sources[kid]), metadata_pairs=metadata_count, completed=done,
            matches=counts['match'], false_clear=counts['false_clear'], false_block=counts['false_block'],
            unknown_samples=unresolved, unattempted_samples=unattempted,
            has_100_distinct_completed=done == 100 and len(keys) == 100 and len(sources[kid]) == 100
                and {key[1] for key in keys} == set(range(1, 101)) and metadata_count == 100,
            metadata_only_untested=len(keys) == 0))
    totals = Counter(completed.values())
    return dict(schema_version=1, validated=True,
        counts=dict(requested_samples=len(expected), result_attempts=len(results), completed=len(completed),
            matches=totals['match'], false_clear=totals['false_clear'], false_block=totals['false_block'],
            unknown_attempts=sum(v for k, v in statuses.items() if k != 'Completed'),
            unresolved_samples=sum(key in attempts and key not in completed for key in expected),
            unattempted_samples=sum(key not in attempts for key in expected), statuses=dict(sorted(statuses.items()))),
        coverage=dict(sampled_keeps=len(keeps), fully_compared_keeps=sum(k['has_100_distinct_completed'] for k in keeps),
            unsupported_keeps=len(unsupported), all_sampled_keeps_have_100_completed=bool(keeps) and all(k['has_100_distinct_completed'] for k in keeps),
            all_inventory_keeps_tested=not unsupported and bool(keeps) and all(k['has_100_distinct_completed'] for k in keeps)),
        keeps=keeps, unsupported=unsupported,
        mismatches=sorted(mismatches, key=lambda item: (item['keep_id'], item['index'])),
        sampling=dict(seed=metadata.get('Seed'), eye_offset=metadata.get('EyeOffset'),
            inventory_sha256=metadata.get('InventorySha256'), catalog_sha256=metadata.get('CatalogSha256')),
        limitations=[
            'Counts are actual correlated client replies; offline predicted outcomes are not substituted.',
            'CSV endpoint coordinates are requested logical positions, not per-row native visual-coordinate captures.',
            'Model920 Size50 has nominal eye offset60 and zero model float; native terrain/water/downward grounding can still alter visual feet.',
            'Sampler support/headroom validation does not prove gameplay reachability or absence of every client-grounding change.',
            'Only sampled current keep/door/damage states are covered; unsupported and untested keeps remain explicit.',
            'Position restoration is not established by result CSV; inspect the tour progress record separately.'])


def markdown(report):
    c, coverage = report['counts'], report['coverage']
    lines = [f"Actual keep LoS comparisons: {c['completed']} completed; {c['matches']} matches, "
             f"{c['false_clear']} false clears, {c['false_block']} false blocks.", '',
             f"{coverage['fully_compared_keeps']}/{coverage['sampled_keeps']} sampled keeps have exactly 100 distinct completed samples. "
             f"{coverage['unsupported_keeps']} inventory keeps remain unsupported; "
             f"{c['unresolved_samples']} requested samples are inconclusive and {c['unattempted_samples']} are unattempted.", '',
             '| Keep | Requested | Completed | Match | False clear | False block | Unknown | Unattempted |',
             '|---|---:|---:|---:|---:|---:|---:|---:|']
    for k in report['keeps']:
        lines.append('| ' + ' | '.join(str(k[name]) for name in ('keep_id','requested','completed','matches','false_clear','false_block','unknown_samples','unattempted_samples')) + ' |')
    if report['unsupported']:
        lines += ['', 'Unsupported inventory keeps (not counted as matches):', '']
        lines += [f"- Keep {k['keep_id']}, zone {k['zone']}: {k['reason']}" for k in report['unsupported']]
    if 'native_verification' in report:
        n = report['native_verification']
        lines += ['', f"Native readiness verified for {n['nativeVerifiedComparisons']} completed comparisons across {n['batches']} batches. "
                  f"Maximum absolute endpoint delta XYZ: {n['maxAbsoluteEndpointDeltaXYZ']} world units; "
                  f"{n['endpointsWithNonzeroDelta']} distinct captured endpoints differ from requested coordinates.",
                  f"Explicit input-path provenance: {n['runInputVerifiedBatches']}/{n['batches']} batches; "
                  f"retained manifest hashes recomputed: {n['manifestHashRecomputedBatches']}/{n['batches']}.", n['limitation']]
    lines += ['', 'Limits of this comparison:', ''] + ['- ' + x for x in report['limitations']]
    return '\n'.join(lines) + '\n'


def verify_native(report, results, directory, sample_path):
    """Validate ready snapshots; absence of legacy provenance is reported explicitly."""
    cache = {}
    verified = 0
    maximum = [0.0, 0.0, 0.0]
    differing = set()
    mismatch_index = {(m['keep_id'], m['index']): m for m in report['mismatches']}
    def path_key(value):
        return os.path.normcase(os.path.abspath(value)).replace('\\', '/').casefold()
    def timestamp(value):
        parsed = datetime.fromisoformat(value.replace('Z', '+00:00'))
        if parsed.tzinfo is None:
            raise ValueError('Audit/result timestamps must include UTC offset')
        return parsed
    def vector(value):
        if not isinstance(value, list) or len(value) != 3 or not all(isinstance(v, (int, float)) and math.isfinite(v) for v in value):
            raise ValueError('Invalid native endpoint vector')
        return value
    for row in results:
        if row['status'] != 'Completed':
            continue
        if boolean(row.get('native_ready')) is not True:
            raise ValueError('Native audit verification requested for an unacknowledged completed row')
        digest = row.get('batch_sha256', '')
        if re.fullmatch(r'[0-9a-fA-F]{64}', digest) is None:
            raise ValueError('Invalid result batch SHA256')
        digest = digest.upper()
        kid = integer(row, 'keep_id')
        if digest not in cache:
            path = directory / f'keep{kid:03}-{digest}.json'
            raw = path.read_bytes()
            audit = json.loads(raw)
            if audit.get('manifest_sha256', '').upper() != digest or audit.get('keep_id') != kid:
                raise ValueError('Native audit batch/keep mismatch')
            if audit.get('ready') is not True or audit.get('errors') != [] or audit.get('expected_ids') != 200:
                raise ValueError('Native audit did not verify 200 ready endpoints')
            if not audit.get('batch_id'):
                raise ValueError('Missing native batch identity')
            native = audit['native']
            if native.get('world_mode') != 1 or native.get('missing_ids') != [] or len(native.get('entities', [])) != 200:
                raise ValueError('Incomplete native endpoint capture')
            origin = audit['native_to_world_origin']
            if len(origin) != 2 or not all(isinstance(v, (int, float)) and math.isfinite(v) for v in origin):
                raise ValueError('Invalid native-to-world origin')
            tolerance = vector(audit['tolerance_world_units'])
            if any(tolerance[i] < 0 or tolerance[i] > (8, 8, 128)[i] for i in range(3)):
                raise ValueError('Native audit exceeds allowed readiness tolerances')
            entities = {}
            for entity in native['entities']:
                oid = entity['object_id']
                if oid in entities or not 0 < oid < 65536:
                    raise ValueError('Duplicate/invalid native object ID')
                if (entity.get('model', -1) & 0x3fff) != 920 or entity.get('tall') != 75 or entity.get('eye_offset') != 60 or not entity.get('flying') or not entity.get('active'):
                    raise ValueError('Unexpected native model/Tall/eye/flying/active state')
                if entity.get('visual_handle', 0) <= 0 or int(entity.get('visual_root', '0'), 16) == 0:
                    raise ValueError('Native endpoint lacks a visual handle/root')
                p = vector(entity['native_visual_xyz'])
                entities[oid] = [p[0] + origin[0], p[1] + origin[1], -p[2]]
            deltas = {}
            for endpoint in audit['endpoint_deltas']:
                oid = endpoint['object_id']
                if oid in deltas or oid not in entities:
                    raise ValueError('Duplicate/unrecognized native endpoint delta')
                requested, actual, delta = (vector(endpoint[name]) for name in ('requested', 'actual', 'delta'))
                for axis in range(3):
                    if abs(actual[axis] - entities[oid][axis]) > 0.0001 or abs(actual[axis] - requested[axis] - delta[axis]) > 0.0001:
                        raise ValueError('Native endpoint delta does not match captured coordinates')
                    if abs(delta[axis]) > tolerance[axis]:
                        raise ValueError('Native endpoint outside recorded readiness tolerance')
                deltas[oid] = endpoint
            if len(deltas) != 200:
                raise ValueError('Native audit lacks all 200 endpoint deltas')
            run_input = audit.get('run_input', audit.get('runid'))
            if run_input is not None and path_key(run_input) != path_key(sample_path):
                raise ValueError('Native audit references another tour input')
            manifest_verified = False
            if 'manifest_base64' in audit:
                manifest = base64.b64decode(audit['manifest_base64'], validate=True)
                if hashlib.sha256(manifest).hexdigest().upper() != digest:
                    raise ValueError('Retained manifest does not match its batch SHA256')
                manifest_rows = list(csv.DictReader(io.StringIO(manifest.decode('utf-8-sig'))))
                if len(manifest_rows) != 100:
                    raise ValueError('Retained manifest is not a 100-pair batch')
                seen = set()
                for entry in manifest_rows:
                    if path_key(entry['runid']) != path_key(sample_path) or int(entry['keep_id']) != kid or entry['batch_id'] != audit['batch_id']:
                        raise ValueError('Retained manifest input/keep/batch identity mismatch')
                    for end in ('source', 'target'):
                        oid = int(entry[end + '_id'])
                        if oid in seen or oid not in deltas or [int(entry[end + '_' + axis]) for axis in 'xyz'] != deltas[oid]['requested']:
                            raise ValueError('Retained manifest endpoint mismatch')
                        seen.add(oid)
                manifest_verified = True
                run_input = str(sample_path)
            cache[digest] = dict(audit=audit, deltas=deltas, utc=timestamp(audit['utc']),
                run_input_verified=run_input is not None, manifest_verified=manifest_verified,
                path=str(path.resolve()), sha256=hashlib.sha256(raw).hexdigest())
        batch = cache[digest]
        audit = batch['audit']
        if audit['keep_id'] != kid or audit['zone'] != integer(row, 'zone') or audit['region'] != integer(row, 'region'):
            raise ValueError('Result/native audit world identity mismatch')
        if batch['utc'] > timestamp(row['utc']):
            raise ValueError('Native readiness snapshot postdates the client result')
        proof = {}
        for end in ('source', 'target'):
            oid = integer(row, end + '_id')
            endpoint = batch['deltas'].get(oid)
            requested = [integer(row, end + '_' + axis) for axis in 'xyz']
            if endpoint is None or endpoint['requested'] != requested:
                raise ValueError('Result endpoint ID/coordinates do not match native audit')
            for axis in range(3):
                maximum[axis] = max(maximum[axis], abs(endpoint['delta'][axis]))
            if any(abs(v) > 0.0001 for v in endpoint['delta']):
                differing.add((digest, oid))
            proof[end + '_native_feet'] = endpoint['actual']
            proof[end + '_native_eye'] = endpoint['actual'][:2] + [endpoint['actual'][2] + 60]
            proof[end + '_native_delta'] = endpoint['delta']
        key = (kid, integer(row, 'index'))
        if key in mismatch_index:
            mismatch_index[key].update(proof, native_batch_sha256=digest, native_audit_utc=audit['utc'])
        verified += 1
    report['native_verification'] = dict(nativeVerifiedComparisons=verified, batches=len(cache),
        runInputVerifiedBatches=sum(b['run_input_verified'] for b in cache.values()),
        manifestHashRecomputedBatches=sum(b['manifest_verified'] for b in cache.values()),
        maxAbsoluteEndpointDeltaXYZ=maximum, endpointsWithNonzeroDelta=len(differing),
        audits=[dict(batch_sha256=digest, path=b['path'], sha256=b['sha256'],
                     run_input_verified=b['run_input_verified'], manifest_hash_recomputed=b['manifest_verified']) for digest, b in sorted(cache.items())],
        limitation='One pre-query native snapshot per batch; no guarantee against later scene changes. Nonzero deltas are preserved, not treated as exact endpoint parity.')
    report['limitations'][1] = 'CSV coordinates are requested logical positions. Linked native audits capture actual visual feet once per batch before queries; their measured deltas are reported separately.'
    if any(not b['run_input_verified'] or not b['manifest_verified'] for b in cache.values()):
        report['limitations'].append('Legacy audit files lack run-input and/or retained-manifest bytes; their native endpoints are verified against result IDs/coordinates and recorded batch hash, but missing provenance was not reconstructed.')


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--input', type=Path, nargs='+', required=True, help='One or more actual results CSVs')
    p.add_argument('--samples', type=Path, required=True)
    p.add_argument('--metadata', type=Path, required=True)
    p.add_argument('--output', type=Path, required=True, help='JSON report; sibling Markdown/mismatches JSON also written')
    p.add_argument('--native-audit-directory', type=Path)
    args = p.parse_args()
    results = []
    for path in args.input:
        for line, row in enumerate(read_csv(path), 2):
            row.update(_file=str(path.resolve()), _line=line)
            results.append(row)
    report = summarize(read_csv(args.samples), results, json.loads(args.metadata.read_text(encoding='utf-8-sig')))
    if args.native_audit_directory:
        verify_native(report, results, args.native_audit_directory, args.samples)
    paths = [*args.input, args.samples, args.metadata]
    report['provenance'] = [{'path': str(path.resolve()), 'sha256': hashlib.sha256(path.read_bytes()).hexdigest()} for path in paths]
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    args.output.with_suffix('.md').write_text(markdown(report), encoding='utf-8')
    args.output.with_name(args.output.stem + '-mismatches.json').write_text(json.dumps(report['mismatches'], indent=2) + '\n', encoding='utf-8')
    print(json.dumps({'counts': report['counts'], 'coverage': report['coverage'],
                      'nativeVerifiedComparisons': report.get('native_verification', {}).get('nativeVerifiedComparisons', 0), 'output': str(args.output)}))


if __name__ == '__main__':
    main()
