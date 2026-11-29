"""Adds game1127 function names to a btmod crash report.

    python symbolize.py crash-20261128-182642-36672.txt [functions.tsv] [symbols.tsv]

Every "(VA 0x......)" in the report gets the function it falls in, from the
re-game1127 Ghidra export (default C:/games/btnew/re-game1127/export/functions.tsv)
and the btmod names in ../game1127/symbols.tsv, which win where both have one.
Prints the annotated report; the file is left as it is.
"""

import bisect
import pathlib
import re
import sys

HERE = pathlib.Path(__file__).resolve().parent
DEFAULT_FUNCTIONS = pathlib.Path("C:/games/btnew/re-game1127/export/functions.tsv")
DEFAULT_SYMBOLS = HERE.parent / "game1127" / "symbols.tsv"


def load_functions(path):
    rows = []
    if not path.exists():
        return rows
    with path.open(encoding="utf-8") as table:
        next(table, None)
        for line in table:
            parts = line.rstrip("\n").split("\t")
            if len(parts) < 3:
                continue
            rows.append((int(parts[0], 16), int(parts[1] or 0), parts[2]))
    return rows


def load_btmod_names(path):
    names = {}
    if not path.exists():
        return names
    for line in path.read_text(encoding="utf-8").splitlines():
        parts = line.split("\t")
        if len(parts) >= 3 and parts[0] == "fn":
            names[int(parts[2], 16)] = parts[1]
    return names


def main(argv):
    if len(argv) < 2:
        print(__doc__)
        return 2
    report = pathlib.Path(argv[1]).read_text(encoding="utf-8", errors="replace")
    functions = sorted(load_functions(pathlib.Path(argv[2]) if len(argv) > 2 else DEFAULT_FUNCTIONS))
    btmod_names = load_btmod_names(pathlib.Path(argv[3]) if len(argv) > 3 else DEFAULT_SYMBOLS)
    starts = [row[0] for row in functions]

    def name_for(va):
        i = bisect.bisect_right(starts, va) - 1
        if i < 0:
            return None
        start, size, name = functions[i]
        if size and va >= start + size:
            return None
        return f"{btmod_names.get(start, name)}+0x{va - start:X}"

    def annotate(match):
        name = name_for(int(match.group(1), 16))
        return match.group(0) + (f" {name}" if name else "")

    print(re.sub(r"\(VA 0x([0-9A-Fa-f]+)\)", annotate, report), end="")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
