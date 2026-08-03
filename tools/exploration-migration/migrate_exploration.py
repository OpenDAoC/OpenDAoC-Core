#!/usr/bin/env python3
"""Generate the standalone MariaDB exploration migration SQL file."""

from __future__ import annotations

import argparse
from pathlib import Path


def parse_args() -> argparse.Namespace:
    directory = Path(__file__).resolve().parent
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--output",
        type=Path,
        default=directory / "exploration_migration.sql",
        help="output SQL path (default: beside this generator)",
    )
    parser.add_argument(
        "--batch-size",
        type=int,
        default=25_000,
        help="legacy rows committed per batch (default: 25000)",
    )
    args = parser.parse_args()
    if args.batch_size < 100 or args.batch_size > 250_000:
        parser.error("--batch-size must be between 100 and 250000")
    return args


def main() -> int:
    args = parse_args()
    directory = Path(__file__).resolve().parent
    template_path = directory / "exploration_migration.template.sql"
    sql = template_path.read_text(encoding="utf-8")
    sql = sql.replace("{{BATCH_SIZE}}", str(args.batch_size))

    output_path = args.output.resolve()
    output_path.parent.mkdir(parents=True, exist_ok=True)
    output_path.write_text(sql, encoding="utf-8", newline="\n")
    print(f"Generated runnable migration: {output_path}")
    print(f"Batch size: {args.batch_size:,} legacy rows per commit")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
