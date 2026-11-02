"""Convert canonical tiny-mpk extracted monsters.csv; never reads an archive itself."""
import argparse
import csv
import hashlib
import json
from pathlib import Path

p = argparse.ArgumentParser(description=__doc__)
p.add_argument("evidence_directory", type=Path)
p.add_argument("output", type=Path)
a = p.parse_args()
evidence = json.loads((a.evidence_directory / "evidence.json").read_text())
payload = (a.evidence_directory / "monsters.csv").read_bytes()
if hashlib.sha256(payload).hexdigest() != evidence["entrySha256"]:
    raise ValueError("Extracted payload differs from canonical tiny-mpk evidence")
rows = csv.reader(payload.decode("cp1252").splitlines())
next(rows)
header = next(rows)
if header[0] != "ID" or header[13] != "Tall" or header[32:34] != ["height", "height"]:
    raise ValueError("Unexpected monsters.csv schema")
models = {}
for row in rows:
    if not row or not row[0].strip():
        continue
    model, tall = int(row[0]), int(row[13] or 0)
    low, high = int(row[32] or 0), int(row[33] or 0)
    values = (tall, low, high)
    if (not 0 <= model < 16384 or not 0 <= tall <= 32767 or not -32768 <= low <= high <= 32767
            or (model in models and models[model] != values)):
        raise ValueError(f"Invalid or duplicate model {model}")
    models[model] = values
asset = {"Version": 1, "SourceArchiveSha256": evidence["archiveSha256"],
         "SourceEntrySha256": evidence["entrySha256"],
         "Policy": "NPC Tall * Size / 50, then * 4 / 5, integer truncation at both stages; players retain 64. Visual offset is zero when FloatMax is zero, otherwise FloatMin for equal bounds or FloatMin+(FloatMax-FloatMin-1)/2 truncated; no Size scaling. Native per-spawn random offset cannot be reproduced exactly.",
         "Models": [{"Model": model, "Tall": values[0], "FloatMin": values[1], "FloatMax": values[2]}
                    for model, values in sorted(models.items())]}
a.output.parent.mkdir(parents=True, exist_ok=True)
with a.output.open("x", encoding="utf-8") as stream:
    json.dump(asset, stream, indent=2)
    stream.write("\n")
print(f"Exported {len(models)} models; maximum Tall {max(v[0] for v in models.values())}; model603 {models.get(603)}; model920 {models.get(920)}")
