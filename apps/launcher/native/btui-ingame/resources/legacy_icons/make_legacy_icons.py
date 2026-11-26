r"""Builds the legacy (Shrouded Isles) icon data for btui_stats_panel.dll.

Shrouded Isles clients drew spell and style icons straight from 22 sheets of
100 pictures each, borders painted in. Later clients compose each icon from a
picture and a border (icons.csv). legacy_icons_win.cpp brings the old pictures
back. This script takes what it needs from an SI client and a 1.127 client:

- the icon and name of every spell and style in the SI gamedata.mpk
  spells.csv and styles.csv -> src/legacy_icons_data.generated.h
- only the SI pictures the DLL can draw: it runs the DLL's matching (see
  legacy_icons_win.cpp MapRows) on the 1.127 client's spells.csv, styles.csv
  and icons.csv, and adds every picture SI's own tables name (so spells added
  to the client later still find theirs). They are packed, per SI palette,
  into 8-bit sheets SI1.bmp, SI2.bmp, ...
- spells SI never had: custom_icons.json lists each (spellId and its Icon
  column = the client spells.csv id the server sends). They get the picture
  the cata+ client's classic icon set (--classic, icons/classic/) draws for
  that id, frame painted in, packed into 24-bit BT1.bmp, BT2.bmp, ... (icon
  ids 2200 and up).

The sheets are game client files: they go to icons/legacy/ in a btclient
checkout (--btclient), which the launcher patches into every game folder. The
header records each sheet's FNV-1a hash; the DLL draws only from sheets that
match, so a client and launcher out of step keep the modern icons. Run it
again after changing custom_icons.json or when the client's spell tables
change, and ship both (btclient and this repo):

    python resources/legacy_icons/make_legacy_icons.py --si D:/games/sidaoc --si164 <1.64 client> --client C:/games/btnew --classic D:/games/daoc2022 --btclient <btclient checkout>
"""

from __future__ import annotations

import argparse
import csv
import io
import json
import re
import struct
import zlib
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
HEADER = ROOT / "src" / "legacy_icons_data.generated.h"
SHEET_FOLDER = Path("icons") / "legacy"  # in the game folder (btclient)
CUSTOM = HERE / "custom_icons.json"

# SI game.dll pushes the sheet names in this order; icon id / 100 picks one.
SHEETS = (
    "SPL1 ITM1 WPNS1 SPL2 SKILL1 ITM2 COMBAT1 COMBAT2 SPL3 SPL4 SPL5 SPL6 SPL7 "
    "SPL8 SPL9 SPL10 COMBAT3 COMBAT4 COMBAT5 SPL11 SPL12 SPL13"
).split()
SI_ICONS = len(SHEETS) * 100
ICON_ROWS = 0x1838  # icons.csv rows the 1.127 client has room for


def read_mpk(path: Path) -> dict[str, bytes]:
    data = path.read_bytes()
    if data[:4] != b"MPAK":
        raise SystemExit(f"{path}: not an MPAK archive")
    header = bytes(data[5 + i] ^ i for i in range(16))
    dir_size, name_size, count = struct.unpack_from("<III", header, 4)
    pos = 21 + name_size
    directory = zlib.decompress(data[pos:pos + dir_size])
    payload = data[pos + dir_size:]
    entries: dict[str, bytes] = {}
    for index in range(count):
        entry = directory[index * 0x11C:(index + 1) * 0x11C]
        name = entry[:256].split(b"\0")[0].decode("latin1").lower()
        size, offset, compressed = struct.unpack_from("<III", entry, 268)
        entries[name] = zlib.decompress(payload[offset:offset + compressed]) if size else b""
    return entries


def csv_rows(text: bytes):
    return csv.reader(io.StringIO(text.decode("latin1")))


def number(text: str) -> int:
    """atoi, as the client reads its csv files."""
    match = re.match(r"\s*(-?\d+)", text)
    return int(match.group(1)) if match else 0


def icons(text: bytes, max_id: int) -> list[tuple[int, int, str]]:
    """(id, icon, name) of every SI row whose first column is an id and third an icon."""
    rows: dict[int, tuple[int, str]] = {}
    for row in csv_rows(text):
        if len(row) < 3 or not row[0].strip().isdigit():
            continue
        record, icon = int(row[0]), row[2].strip()
        if 0 < record < max_id and icon.isdigit() and int(icon) < SI_ICONS:
            rows[record] = (int(icon), row[1].strip())
    return [(record, icon, name) for record, (icon, name) in sorted(rows.items())]


def client_table(text: bytes, max_id: int) -> dict[int, tuple[str, int]]:
    """1.127 spells.csv / styles.csv: id -> (name as the client keeps it, icons.csv row)."""
    out: dict[int, tuple[str, int]] = {}
    for row in csv_rows(text):
        if len(row) > 2 and row[0].strip().isdigit() and 0 < int(row[0]) < max_id:
            out[int(row[0])] = (row[1].strip()[:63], number(row[2]))
    return out


def c_string(text: str) -> str:
    safe = "".join(c for c in text if c.isascii() and c.isprintable() and c not in '"\\')
    return f'"{safe}"'


def table(name: str, rows: list[tuple[int, int, str]]) -> str:
    lines = [f"inline constexpr LegacyIcon {name}[] = {{"]
    lines += [f"    {{{record}, {icon}, {c_string(text)}}}," for record, icon, text in rows]
    lines.append("};")
    return "\n".join(lines)


# ---- The DLL's matching (legacy_icons_win.cpp), to know which pictures it uses

IGNORED = set("the and from for with minor lesser greater superior major improved weak strong enhanced empty lore".split())


def name_words(name: str) -> list[str]:
    return [w for w in re.findall(r"[a-z]+", name.lower()) if len(w) >= 3 and w not in IGNORED]


def squashed(name: str) -> str:
    return "".join(c.lower() for c in name if c.isascii() and c.isalnum())


def same_spell(si_name: str, client_name: str) -> bool:
    if squashed(si_name) == squashed(client_name):
        return True
    for a in name_words(client_name):
        for b in name_words(si_name):
            shorter, longer = (a, b) if len(a) < len(b) else (b, a)
            if a == b or (len(shorter) >= 4 and longer.startswith(shorter)):
                return True
    return False


def first_max(counts: dict[int, int], key=None) -> int:
    """std::max_element over a std::map: the first (lowest) key with the largest value."""
    key = key or (lambda item: item[1])
    best = None
    for item in sorted(counts.items()):
        if best is None or key(item) > key(best):
            best = item
    return best[0]


def drawn_icons(si: dict[str, list], client: dict[str, bytes], blank: set[int]) -> set[int]:
    spells = client_table(client["spells.csv"], 20000)
    styles = client_table(client["styles.csv"], 1000)
    pictures: dict[int, tuple[int, int]] = {}
    for row in csv_rows(client["icons.csv"]):
        if len(row) > 3 and row[0].strip().isdigit():
            pictures[int(row[0])] = (number(row[2]), number(row[3]))

    def picture(row: int) -> int:
        return pictures.get(row, (0, 0))[0]

    def tier(row: int) -> int:
        border = pictures.get(row, (0, 0))[1]
        return border + 1 if -1 <= border <= 3 else -1

    votes: dict[int, dict[int, int]] = {}
    legacy: dict[int, int] = {}
    named = {icon for _, icon, _ in si["spells"] + si["styles"] if icon not in blank}
    for records, listed in ((spells, si["spells"]), (styles, si["styles"])):
        for record, icon, si_name in listed:
            if record not in records:
                continue
            name, row = records[record]
            if not name or not same_spell(si_name, name) or icon in blank or not 0 < row < ICON_ROWS:
                continue
            votes.setdefault(row, {}).setdefault(icon, 0)
            votes[row][icon] += 1
    for row, counts in votes.items():
        legacy[row] = first_max(counts, key=lambda item, row=row: (item[1], item[0] == row))
    for records in (spells, styles):
        for record in sorted(records):
            name, row = records[record]
            if name and 0 < row < SI_ICONS and row not in legacy and row not in blank:
                legacy[row] = row
                votes.setdefault(row, {})[row] = votes.get(row, {}).get(row, 0) + 1
    by_tier: dict[tuple[int, int], dict[int, int]] = {}
    for row in sorted(votes):
        if picture(row) >= 0:
            bucket = by_tier.setdefault((picture(row), tier(row)), {})
            bucket[legacy[row]] = bucket.get(legacy[row], 0) + sum(votes[row].values())
    shared: set[int] = set()
    for records in (spells, styles):
        for record in sorted(records):
            name, row = records[record]
            if not name or not 0 < row < ICON_ROWS or row in legacy:
                continue
            candidates: dict[int, int] = {}
            for (their_picture, their_tier), counts in by_tier.items():
                if their_picture != picture(row):
                    continue
                for icon, count in counts.items():
                    if their_tier == tier(row):
                        candidates[icon] = candidates.get(icon, 0) + count * 1000
                    elif tier(row) >= 0 and their_tier >= 0:
                        stepped = icon + tier(row) - their_tier
                        if stepped >= 0 and stepped // 100 == icon // 100 and stepped not in blank:
                            candidates[stepped] = candidates.get(stepped, 0) + count
            if candidates:
                legacy[row] = first_max(candidates)
                shared.add(row)
    return set(legacy.values()) | named


# ---- Sheets ---------------------------------------------------------------

def read_bmp8(path: Path) -> tuple[int, int, bytes, bytes, int]:
    """(width, height, palette BGRA bytes, pixel indices, row stride) of an 8-bit BMP (bottom-up rows)."""
    data = path.read_bytes()
    offset = struct.unpack_from("<I", data, 10)[0]
    header_size, width, height, _, bits = struct.unpack_from("<IiiHH", data, 14)
    colours = struct.unpack_from("<I", data, 46)[0] or 256
    if bits != 8:
        raise SystemExit(f"{path}: expected an 8-bit BMP")
    palette = data[14 + header_size:14 + header_size + colours * 4]
    return width, height, palette, data[offset:], (width + 3) & ~3


def cell_pixels(sheet: tuple, cell: int) -> list[bytes]:
    """The 32 top-down rows of palette indices of a cell."""
    width, height, palette, pixels, stride = sheet
    x0, y0 = (cell % 10) * 32, (cell // 10) * 32
    return [pixels[(height - 1 - y) * stride + x0:(height - 1 - y) * stride + x0 + 32] for y in range(y0, y0 + 32)]


def blank_cells(sheets: list[tuple]) -> set[int]:
    """Icon ids whose cell is an empty placeholder: a stone or black square
    repeated across the sheets, or one flat colour. Real pictures are coloured."""
    cores: dict[int, tuple] = {}
    grey: dict[int, bool] = {}
    for index, sheet in enumerate(sheets):
        palette = sheet[2]
        rgb = [(palette[i * 4 + 2], palette[i * 4 + 1], palette[i * 4]) for i in range(len(palette) // 4)]
        for cell in range(100):
            rows = cell_pixels(sheet, cell)
            core = tuple(rgb[p] for row in rows[10:22] for p in row[10:22])
            cores[index * 100 + cell] = core
            grey[index * 100 + cell] = max(max(c) - min(c) for c in core) < 48
    counts: dict[tuple, int] = {}
    for core in cores.values():
        counts[core] = counts.get(core, 0) + 1
    return {i for i, core in cores.items() if len(set(core)) == 1 or (counts[core] > 1 and grey[i])}


def write_bmp(path: Path, rows: list[bytes], bits: int, palette: bytes = b"") -> None:
    """A bottom-up BMP 320 wide of top-down rows (8-bit indices or 24-bit BGR)."""
    width = 320
    stride = (width * bits // 8 + 3) & ~3
    body = b"".join(row.ljust(stride, b"\0") for row in reversed(rows))
    offset = 54 + len(palette)
    header = struct.pack("<2sIHHI", b"BM", offset + len(body), 0, 0, offset)
    info = struct.pack("<IiiHHIIiiII", 40, width, len(rows), 1, bits, 0, len(body), 2835, 2835,
                       len(palette) // 4, 0)
    path.write_bytes(header + info + palette + body)


def fnv1a64(data: bytes) -> int:
    value = 0xCBF29CE484222325
    for byte in data:
        value = ((value ^ byte) * 0x100000001B3) & 0xFFFFFFFFFFFFFFFF
    return value


def pack_si(out: Path, sheets: list[tuple], drawn: set[int]) -> tuple[list[tuple[str, int]], list[tuple[int, int]]]:
    """Packs the drawn SI cells, sheet by sheet palette, into SI<n>.bmp.
    Returns the packed sheets (name, rows) and (SI icon, sheet index * 100 + cell)."""
    groups: dict[bytes, list[int]] = {}
    for icon in sorted(drawn):
        groups.setdefault(sheets[icon // 100][2], []).append(icon)
    out_sheets: list[tuple[str, int]] = []
    cells: list[tuple[int, int]] = []
    for palette, members in groups.items():
        for start in range(0, len(members), 100):
            chunk = members[start:start + 100]
            index = len(out_sheets)
            rows = [b""] * (((len(chunk) + 9) // 10) * 32)
            for cell, icon in enumerate(chunk):
                for y, line in enumerate(cell_pixels(sheets[icon // 100], icon % 100)):
                    rows[(cell // 10) * 32 + y] += line
                cells.append((icon, index * 100 + cell))
            name = f"SI{index + 1}"
            write_bmp(out / f"{name}.bmp", rows, 8, palette)
            out_sheets.append((name, len(rows) // 32))
    return out_sheets, cells


# 1.127 picture sheets (icons.csv baseIconId / 100); the cata+ client's
# icons/classic/ has the classic drawing of the spell and combat ones, frames
# painted in.
PICTURE_SHEETS = (
    "SPL_0 SPL_100 SPL_200 SPL_300 SPL_400 CBT_500 CBT_600 CBT_700 CBT_800 WPN_900 "
    "WPN_1000 WPN_1100 ITM_1200 ITM_1300 ITM_1400 ITM_1500 SKL_1600 WPN_1700 SPL_1800"
).split()


# Multipliers for the neutral shading behind a glyph. Keep its colored
# pixels, bevel and black linework intact at the original resolution.
BACKING_RGB = {
    "neutral": (255, 255, 255), "green": (72, 225, 72),
    "blue": (85, 145, 255), "yellow": (244, 208, 65), "purple": (215, 95, 205),
}


def shade_backing(picture, color):
    tint = BACKING_RGB[color]
    for y in range(3, 29):
        for x in range(3, 29):
            rgb = picture.getpixel((x, y))
            if max(rgb) - min(rgb) <= 22:
                picture.putpixel((x, y), tuple(v * scale // 255 for v, scale in zip(rgb, tint)))


def pack_custom(out: Path, first_sheet: int, client: dict[str, bytes], classic: Path, si_heals, si_folder: Path, si164_folder: Path) -> tuple[list[tuple[str, int]], list[tuple[int, int]], list[tuple[int, int, str]]]:
    """Pack explicit spell pictures from the later client's classic icon sheets.
    Resolve each spell to its base picture and apply the optional SI rank frame.
    Return the sheet dimensions, packed cells, and spell-to-icon assignments.
    Custom icon IDs start at 2200.
    """
    from PIL import Image, ImageDraw

    spell_rows = client_table(client["spells.csv"], 1 << 30)
    base_of = {int(row[0]): number(row[2]) for row in csv_rows(client["icons.csv"])
               if len(row) > 2 and row[0].strip().isdigit()}
    files = {p.stem.upper(): p for p in classic.iterdir() if p.suffix.lower() == ".bmp"}
    si_files = {p.stem.upper(): p for p in si_folder.iterdir() if p.suffix.lower() == ".bmp"}
    entries = json.loads(CUSTOM.read_text(encoding="utf8")) if CUSTOM.exists() else []
    frame_columns = {"neutral": 5, "green": 6, "blue": 7, "yellow": 8, "purple": 9}
    order: dict[tuple[Path, int, str | None, str | None, bool], int] = {}
    spells: dict[int, tuple[int, str]] = {}
    for entry in entries:
        if entry["icon"] not in spell_rows:
            raise SystemExit(f"spell {entry['spellId']}: client spells.csv has no id {entry['icon']}")
        row = spell_rows[entry["icon"]][1]
        if "si164Picture" in entry:
            base = entry["si164Picture"]
            # The 1.64 client added ITM3 and SPL14 after SPL13. Its painted
            # ranks include the border, targeting marks and interior colors.
            sheets164 = (*SHEETS, "ITM3", "SPL14")
            if 2400 <= base < 2500:
                path = files["SKL_1600"]
            else:
                path = si164_folder / (sheets164[base // 100] + "_B.bmp")
            if not path.is_file():
                raise SystemExit(f"missing 1.64 source sheet {path}")
        elif "siPicture" in entry:
            base = entry["siPicture"]
            path = si_files.get(SHEETS[base // 100] + "_B") if 0 <= base < SI_ICONS else None
        else:
            base = base_of.get(row, -1)
            path = files.get(PICTURE_SHEETS[base // 100]) if 0 <= base < len(PICTURE_SHEETS) * 100 else None
        if path is None:
            raise SystemExit(f"spell {entry['spellId']} ({entry['name']}): missing classic picture {base}")
        key = (path, base % 100, entry.get("frame"), entry.get("backing"), entry.get("offensiveProc", False))
        spells[entry["icon"]] = (SI_ICONS + order.setdefault(key, len(order)), entry["name"])
    bases = list(order)
    out_sheets: list[tuple[str, int]] = []
    cells: list[tuple[int, int]] = []
    opened: dict[Path, Image.Image] = {}
    for start in range(0, len(bases), 100):
        chunk = bases[start:start + 100]
        index = first_sheet + len(out_sheets)
        rows = [b""] * (((len(chunk) + 9) // 10) * 32)
        for cell, (path, base, frame, backing, offensive_proc) in enumerate(chunk):
            if path not in opened:
                with Image.open(path) as source:
                    opened[path] = source.convert("RGB")
            x, y = base % 10 * 32, base % 100 // 10 * 32
            picture = opened[path].crop((x, y, x + 32, y + 32))
            if backing is not None:
                shade_backing(picture, backing)
            if frame is not None:
                # The SI Major heal line supplies unmarked, rank-colored frames.
                left = frame_columns["purple" if frame == "red" else frame] * 32
                framed = si_heals.crop((left, 64, left + 32, 96))
                if frame == "red":
                    red, green, _ = framed.split()
                    framed = Image.merge("RGB", (red, green, green))
                framed.paste(picture.crop((3, 3, 29, 29)), (3, 3))
                picture = framed
            if offensive_proc:
                # Red trigger pip at the lower right of the self-buff, as on
                # the classic proc icon. Keep it outside the spiral.
                pen = ImageDraw.Draw(picture)
                pen.ellipse((24, 24, 30, 30), fill=(175, 54, 45), outline=(25, 13, 16))
                pen.ellipse((26, 26, 28, 28), fill=(48, 17, 22))
            rgb = picture.tobytes()
            for line_y in range(32):
                line = rgb[line_y * 96:(line_y + 1) * 96]
                rows[(cell // 10) * 32 + line_y] += bytes(b for px in range(32) for b in (line[px * 3 + 2], line[px * 3 + 1], line[px * 3]))
            cells.append((SI_ICONS + start + cell, index * 100 + cell))
        name = f"BT{len(out_sheets) + 1}"
        write_bmp(out / f"{name}.bmp", rows, 24)
        out_sheets.append((name, len(rows) // 32))
    return out_sheets, cells, [(spell, icon, name) for spell, (icon, name) in sorted(spells.items())]


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--si", type=Path, required=True, help="Shrouded Isles client folder")
    parser.add_argument("--client", type=Path, required=True, help="1.127 client folder (gamedata.mpk)")
    parser.add_argument("--si164", type=Path, required=True, help="1.64 client with the original ranked SPL13 and SPL14 cells")
    parser.add_argument("--classic", type=Path, required=True, help="cata+ client folder (icons/classic/)")
    parser.add_argument("--btclient", type=Path, required=True, help="btclient checkout to write icons/legacy/ into")
    args = parser.parse_args()

    sheets = []
    for sheet in SHEETS:
        source = next((p for p in (args.si / "icons").iterdir() if p.name.lower() == f"{sheet}_b.bmp".lower()), None)
        if source is None:
            raise SystemExit(f"missing {sheet}_B.bmp in {args.si / 'icons'}")
        sheets.append(read_bmp8(source))
    blank = blank_cells(sheets)

    mpk = read_mpk(args.si / "gamedata.mpk")
    si = {"spells": icons(mpk["spells.csv"], 20000), "styles": icons(mpk["styles.csv"], 1000)}
    client = read_mpk(args.client / "gamedata.mpk")
    drawn = drawn_icons(si, client, blank)
    # SI mixes artwork within the Healer's two single-target heal lines.
    # Preserve each rank's frame while selecting the matching unmarked glyph.
    spell_icons = dict(enumerate((825, 825, 826, 826, 827, 827, 828, 828), 3051))
    spell_icons.update(enumerate((820, 820, 821, 821, 822, 823, 824), 3061))
    # Five single-target Shaman diseases use the red spiral from SPL4_B.
    # Later clients added the last three ranks under new spell IDs.
    spell_icons.update({3421: 940, 3422: 941, 15242: 942, 15243: 943, 15244: 944})
    # The AF sheet alternates gray and colored frames. These shared shield
    # IDs are the ones the server sends for Hibernian caster AF buffs.
    spell_icons.update({5: 1003, 7: 1005, 26: 1007, 9: 1009})
    spell_icons.update({4322: 1268, 4323: 1269})  # 30 and 41 absorption
    # Only the area ranks use the oval ground marker. The first two ranks
    # of each area debuff keep their original frame tiers.
    spell_icons.update(dict(enumerate((1566, 1567, 1567, 1568, 1569), 4164)))
    spell_icons.update(dict(enumerate((316, 316, 317, 318, 319), 4383)))
    spell_icons.update(dict(enumerate((1591, 1592, 1593, 1594), 4372)))
    # Warden target AF follows the Cleric shield line. Warden, Friar and
    # Valewalker self haste share the Warden glyph at the client row's rank.
    spell_icons.update(enumerate(range(340, 345), 15185))
    spell_icons.update(enumerate((990, 990, 991, 992, 993, 993, 994), 11218))
    for first in (8070, 15043, 15047, 15051):
        spell_icons.update(enumerate(range(990, 994), first))
    # Use the complete SI area-root cells shared by Patch of Ivy and Vine Field.
    spell_icons.update(enumerate((895, 895, 896, 896, 897, 898, 899), 271))
    # Group endurance chants use the corner-marked endurance glyphs on SPL10.
    spell_icons.update(enumerate(range(1540, 1545), 1081))
    # Mage absorption uses the ward, while Elementalist uses the cross.
    spell_icons.update({532: 1268, 533: 1269})
    # Targeted area roots, area amnesia, group travel and targeted spec AF.
    spell_icons.update(enumerate(range(896, 900), 771))
    spell_icons.update(enumerate(range(1236, 1240), 3312))
    spell_icons.update(enumerate(range(320, 325), 3221))
    spell_icons.update(enumerate(range(340, 345), 15237))
    # Final Midgard baseline group heal and constitution buff.
    spell_icons.update({3044: 364, 3187: 29})
    # Savage shares the Warden haste scythe. Thane uses the combined buff
    # and distinct thick cast-time and thin instant lightning bolts.
    spell_icons.update(enumerate(range(990, 995), 10531))
    spell_icons.update(enumerate((1575, 1575, 1576, 1576, 1577, 1578, 1579), 3531))
    spell_icons.update(enumerate((1360, 1360, 1360, 1361, 1361, 1361, 1362, 1362, 1363, 1364), 3501))
    spell_icons.update(enumerate((1350, 1350, 1351, 1351, 1351, 1352, 1353, 1354), 3542))
    # The same shield-and-star denotes a spirit resistance debuff in both realms.
    for first in (880, 15162):
        spell_icons.update(enumerate(range(1222, 1225), first))
    # Bard group heal song and Champion direct damage.
    spell_icons.update(enumerate(range(1370, 1375), 4971))
    spell_icons.update(enumerate((1115, 1115, 1115, 1116, 1117, 1117, 1118, 1119), 5428))
    # Bard instant single-target mesmerize uses the golden stars.
    spell_icons[5393] = 857
    # Heat resistance follows Illusions of Flame. The Champion's targeted
    # spiritual debuff shares the client's spirit-resistance picture.
    spell_icons.update(enumerate(range(1162, 1165), 2971))
    spell_icons.update({15148: 1222, 15151: 1223, 15152: 1224})
    # Full SI burst-and-oval artwork for the Mentalist area damage line.
    spell_icons.update(enumerate((1470, 1470, 1471, 1471, 1472, 1473, 1474), 4221))
    client_spells = client_table(client["spells.csv"], 20000)
    spells = {spell: (icon, name) for spell, icon, name in si["spells"]}
    for spell, icon in spell_icons.items():
        spells[spell] = (icon, client_spells[spell][0])
        drawn.add(icon)
    si["spells"] = [(spell, icon, name) for spell, (icon, name) in sorted(spells.items())]

    out = args.btclient / SHEET_FOLDER
    out.mkdir(parents=True, exist_ok=True)
    for old in out.glob("*.bmp"):
        old.unlink()
    si_sheets, si_cells = pack_si(out, sheets, drawn)
    from PIL import Image
    with Image.open(args.si / "icons" / "SPL3_B.bmp") as source:
        si_heals = source.convert("RGB")
    bt_sheets, bt_cells, custom = pack_custom(out, len(si_sheets), client, args.classic / "icons" / "classic", si_heals, args.si / "icons", args.si164 / "icons")
    all_sheets = si_sheets + bt_sheets
    cells = sorted(si_cells + bt_cells)

    sheet_list = "\n".join(
        f'    {{"{name}", {rows}, 0x{fnv1a64((out / f"{name}.bmp").read_bytes()):016X}ULL}},' for name, rows in all_sheets)
    cell_list = "\n".join("    " + " ".join(f"{{{icon}, {cell}}}," for icon, cell in cells[i:i + 8])
                          for i in range(0, len(cells), 8))
    HEADER.write_text(
        "// Generated by resources/legacy_icons/make_legacy_icons.py from a Shrouded\n"
        "// Isles client and a 1.127 client. Icon ids are SI's (id / 100 = SI sheet,\n"
        "// id % 100 = cell), then Blackthorn's own from 2200.\n"
        "#pragma once\n\n"
        "#include <cstdint>\n\n"
        "namespace btui::legacy_icons\n{\n"
        "struct LegacyIcon\n{\n    std::uint16_t id;\n    std::uint16_t icon;\n"
        "    const char* name;  // later clients reused some ids for other spells\n};\n\n"
        "struct LegacySheet\n{\n    const char* name;    // icons/legacy/<name>.bmp in the game folder\n"
        "    int rows;            // of 10 cells\n"
        "    std::uint64_t hash;  // FNV-1a of the file\n};\n\n"
        "struct LegacyCell\n{\n    std::uint16_t icon;\n    std::uint16_t cell;  // sheet index * 100 + cell\n};\n\n"
        f"inline constexpr int kLegacySiSheetCount = {len(SHEETS)};  // SI's sheets, icon ids 0..{SI_ICONS - 1}\n\n"
        f"inline constexpr LegacySheet kLegacySheets[] = {{\n{sheet_list}\n}};\n\n"
        "// Every icon with a picture, by icon id. SI's empty placeholder cells and\n"
        "// pictures no spell or style here uses are left out.\n"
        f"inline constexpr LegacyCell kLegacyCells[] = {{\n{cell_list}\n}};\n\n"
        f"{table('kLegacySpellIcons', si['spells'])}\n\n{table('kLegacyStyleIcons', si['styles'])}\n\n"
        "// Spells SI never had (custom_icons.json), drawn with the cata+ client's\n"
        "// classic pictures: client spells.csv id -> icon id.\n"
        f"{table('kLegacyCustomSpellIcons', custom)}\n"
        "}  // namespace btui::legacy_icons\n",
        newline="\n",
    )
    size = sum(p.stat().st_size for p in out.glob("*.bmp"))
    print(f"{len(si_cells)} SI pictures in {len(si_sheets)} sheets, {len(bt_cells)} classic pictures in "
          f"{len(bt_sheets)} sheets ({size // 1024} KB) -> {out}; {len(custom)} spells SI never had -> {HEADER}")


if __name__ == "__main__":
    main()
