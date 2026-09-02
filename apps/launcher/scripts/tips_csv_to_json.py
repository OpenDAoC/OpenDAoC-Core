"""Convert a tips CSV into the tip_data.json format.

Usage:
    python tips_csv_to_json.py <input.csv> [output.json]

If output.json is omitted, the JSON is written next to the CSV as
<input>.json. The first row of the CSV is treated as headers and dropped.
"""

import csv
import json
import sys
from pathlib import Path

# CSV columns are read positionally so the odd header text
# ("Description (BOLD AFTER REVIEW / EDIT)") doesn't matter.
COLUMNS = [
    "TipID",
    "Title",
    "Description",
    "Class",
    "PlayerMinLevel",
    "PlayerMaxLevel",
    "PlayerMinRealmRank",
    "PlayerMaxRealmRank",
    "IsNewbieTip",
    "CanOpenUI",
    "WikiURL",
]


def parse_bool(value: str) -> bool:
    return value.strip().upper() == "TRUE"


def parse_int(value: str) -> int:
    value = value.strip()
    return int(value) if value else 0


def parse_class_ids(value: str) -> list[int]:
    return [int(part) for part in value.split(",") if part.strip()]


def row_to_tip(row: list[str]) -> dict:
    cells = dict(zip(COLUMNS, row))
    return {
        "Title": cells["Title"].strip(),
        "Description": cells["Description"].strip(),
        "ClassID": parse_class_ids(cells["Class"]),
        "PlayerMinLevel": parse_int(cells["PlayerMinLevel"]),
        "PlayerMaxLevel": parse_int(cells["PlayerMaxLevel"]),
        "PlayerMinRealmRank": parse_int(cells["PlayerMinRealmRank"]),
        "PlayerMaxRealmRank": parse_int(cells["PlayerMaxRealmRank"]),
        "TipID": parse_int(cells["TipID"]),
        "IsNewbieTip": parse_bool(cells["IsNewbieTip"]),
        "CanOpenUI": parse_bool(cells["CanOpenUI"]),
        "WikiURL": cells["WikiURL"].strip(),
    }


def convert(csv_path: Path) -> list[dict]:
    with csv_path.open(newline="", encoding="utf-8-sig") as f:
        reader = csv.reader(f)
        rows = [row for row in reader if any(cell.strip() for cell in row)]
    # Drop the header row.
    return [row_to_tip(row) for row in rows[1:]]


def main() -> None:
    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(1)

    csv_path = Path(sys.argv[1])
    out_path = Path(sys.argv[2]) if len(sys.argv) > 2 else csv_path.with_suffix(".json")

    tips = convert(csv_path)
    out_path.write_text(
        json.dumps(tips, indent=2, ensure_ascii=False) + "\n", encoding="utf-8"
    )
    print(f"Wrote {len(tips)} tips to {out_path}")


if __name__ == "__main__":
    main()
