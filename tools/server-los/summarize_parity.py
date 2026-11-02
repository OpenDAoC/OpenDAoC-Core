"""Summarize retained real-client CSV replies without treating absent replies as passes."""
import argparse
import csv
import json
from collections import Counter
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument('results', type=Path)
args = parser.parse_args()
with args.results.open(newline='', encoding='utf-8-sig') as stream:
    rows = list(csv.DictReader(stream))
summary = {}
for zone in ('0', '1', '19', '50'):
    selected = [row for row in rows if row['zone'] == zone]
    completed = [row for row in selected if row['status'] == 'Completed' and row['client_los'] in ('True', 'False')]
    mismatches = [row for row in completed if row['server_los'] != row['client_los']]
    summary[zone] = dict(recorded=len(selected), completed=len(completed),
                         matches=len(completed) - len(mismatches), mismatches=len(mismatches),
                         inconclusive=len(selected) - len(completed),
                         client_clear=sum(row['client_los'] == 'True' for row in completed),
                         client_blocked=sum(row['client_los'] == 'False' for row in completed),
                         mismatch_indices=[int(row['index']) for row in mismatches],
                         statuses=dict(Counter(row['status'] for row in selected)))
print(json.dumps(dict(file=str(args.results), rows=len(rows), zones=summary), indent=2))
