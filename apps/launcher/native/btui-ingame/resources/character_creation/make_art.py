"""Builds the classic (Shrouded Isles) character creation art for btui_stats_panel.dll.

Sources: the SI client's charman folder (D:\\games\\sidaoc\\charman by default):
  charbut.tga    word buttons, 4 states (normal, lit, white, red) x 51 rows, the last an empty plate
  charstat.TGA   the eight attribute words, normal and lit
  charcanpro.TGA Cancel / Proceed / Back, 4 states
  statbut.tga    the + and - buttons, 4 states

and the original (2001) client's charman/chargen.tga (the creation background:
a stone archway, the character standing in it), passed as the second argument;
Blackthorn has it from the Korean "Net Power" 2003-03 disc's client (item 28511
on discmaster.textfiles.com). Its baked-in labels, boxes and +/- are painted out
(the screen draws its own, in SI's English lettering).

Outputs (beside this script), RGBA; the art 2x Lanczos, the lettering 4x re-cut:
  background.tga  the 2001 creation background, labels painted out
  plate.tga       the empty button plate, 4 states side by side
  glyphs.tga      the buttons' lettering cut into letters (white, coverage in alpha)
  stat_words.tga  the attribute words (white, coverage in alpha), normal and lit
  big_words.tga   Cancel / Proceed / Back (white, coverage in alpha)
  stat_buttons.tga the + and - buttons
and ../../src/character_creation_glyphs.h, the letters' places in glyphs.tga.

The game's own race and class names come and go (Blackthorn's classes, not SI's
base classes), so words are set from letters cut out of the SI buttons. Cuts
are by hand: the lettering is too fine for the strokes to split by themselves.
Letters SI never drew (J, O, U, W, X, Y, Z, j, q, x, z) are made from the
nearest SI letter scaled, or set in Georgia.

  python make_art.py [SI charman folder] [2001 chargen.tga] [realesrgan-ncnn-vulkan.exe]
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = sys.argv[1] if len(sys.argv) > 1 else r"D:\games\sidaoc\charman"
BACKGROUND = sys.argv[2] if len(sys.argv) > 2 else None
# Real-ESRGAN (realesrgan-ncnn-vulkan.exe, its models beside it): the lettering
# is AI-upscaled from SI's 23-pixel rows. Without it, Lanczos.
UPSCALER = sys.argv[3] if len(sys.argv) > 3 else None
SCALE = 2
# The lettering (words, letters, attribute words, Cancel / Proceed) is made
# at 4x: doubled (Lanczos), AI-upscaled 4x (Real-ESRGAN, anime model, which
# keeps SI's letter shapes and makes their edges sharp), then brought to 4x.
TEXT_SCALE = 4
ROW = 23
CELL = 97
# The white (third) column of charbut: plain lettering.
TEXT_COLUMN = 2
TOP, BOTTOM = 2, 21

ROWS = {
    "Paladin": 0, "Armsman": 1, "Scout": 2, "Acolyte": 3, "Mage": 5, "Highlander": 10, "Briton": 9,
    "Male": 12, "Female": 13, "Generate": 14, "Short": 15, "Tall": 17, "Delete": 18, "Quit": 19,
    "Fighter": 24, "Rogue": 27, "Troll": 28, "Norseman": 29, "Kobold": 30, "Dwarf": 31, "Viking": 32,
    "Celt": 37, "Lurikeen": 38, "Elf": 40, "Inconnu": 45, "Sylvan": 47, "Disciple": 48,
}
PLATE_ROW = 50

# letter: (word, first column, end column) in the white cell of that word.
CUTS = {
    "A": ("Acolyte", 21, 31), "B": ("Briton", 27, 36), "C": ("Celt", 34, 43), "D": ("Delete", 26, 36),
    "E": ("Elf", 39, 46), "F": ("Fighter", 23, 31), "G": ("Generate", 16, 26), "H": ("Highlander", 11, 21),
    "I": ("Inconnu", 22, 25), "K": ("Kobold", 25, 38), "L": ("Lurikeen", 20, 27), "M": ("Mage", 28, 47),
    "N": ("Norseman", 13, 24), "P": ("Paladin", 24, 33), "Q": ("Quit", 32, 46), "R": ("Rogue", 28, 36),
    "S": ("Short", 28, 37), "T": ("Troll", 32, 40), "V": ("Viking", 27, 37),
    "a": ("Tall", 44, 51), "b": ("Kobold", 47, 54), "c": ("Acolyte", 32, 38), "d": ("Highlander", 63, 71),
    "e": ("Delete", 37, 44), "f": ("Elf", 52, 58), "g": ("Highlander", 26, 33), "h": ("Short", 37, 45),
    "i": ("Highlander", 22, 25), "k": ("Viking", 41, 48), "l": ("Tall", 52, 55), "m": ("Female", 39, 53),
    "n": ("Inconnu", 26, 34), "o": ("Short", 45, 53), "p": ("Disciple", 54, 62), "r": ("Short", 53, 59),
    "s": ("Disciple", 37, 43), "t": ("Short", 59, 67), "u": ("Scout", 52, 60), "v": ("Sylvan", 47, 54),
    "w": ("Dwarf", 37, 50), "y": ("Sylvan", 34, 41),
}
# Made from another letter, scaled to the capitals' height.
SCALED = {"O": "o", "U": "u", "W": "w", "Y": "y"}
FALLBACK = "JXZjqxz'-.,0123456789"
SPACE = 6

# Whole words as SI drew them, used as they are wherever the screen shows that
# word (letters are only joined up for names SI never had): every charbut
# button. The headings are joined up from these letters too: chargen.tga's own
# are too small (about 13 pixels) to upscale cleanly.
WORD_ROWS = {
    "Paladin": 0, "Armsman": 1, "Scout": 2, "Acolyte": 3, "Elementalist": 4, "Mage": 5, "Minstrel": 6,
    "Theurgist": 7, "Avalonian": 8, "Briton": 9, "Highlander": 10, "Saracen": 11, "Male": 12, "Female": 13,
    "Generate": 14, "Short": 15, "Average": 16, "Tall": 17, "Fighter": 24, "Rogue": 27, "Troll": 28,
    "Norseman": 29, "Kobold": 30, "Dwarf": 31, "Viking": 32, "Seer": 33, "Mystic": 36, "Celt": 37,
    "Lurikeen": 38, "Firbolg": 39, "Elf": 40, "Inconnu": 45, "Valkyn": 46, "Sylvan": 47, "Disciple": 48,
}


def load(name):
    return np.asarray(Image.open(os.path.join(SRC, name)).convert("RGB")).astype(np.float32)


def coverage(cell, plate):
    """The lettering's coverage: how far each pixel is lifted from the bare plate."""
    lum = cell.mean(2)
    base = plate.mean(2)
    return np.clip((lum - base) / np.maximum(255.0 - base, 1.0), 0.0, 1.0)


def up(img):
    return img.resize((img.width * SCALE, img.height * SCALE), Image.LANCZOS)


def ai_upscale(img):
    """img (L, white lettering on black) doubled, then Real-ESRGAN x4: 8x."""
    import subprocess
    import tempfile
    pad = 4
    padded = Image.new("L", (img.width + 2 * pad, img.height + 2 * pad), 0)
    padded.paste(img, (pad, pad))
    doubled = padded.resize((padded.width * 2, padded.height * 2), Image.LANCZOS).convert("RGB")
    with tempfile.TemporaryDirectory() as tmp:
        source = os.path.join(tmp, "in.png")
        target = os.path.join(tmp, "out.png")
        doubled.save(source)
        tool = os.path.dirname(os.path.abspath(UPSCALER))
        subprocess.run([UPSCALER, "-i", source, "-o", target, "-n", "realesrgan-x4plus-anime",
                        "-m", os.path.join(tool, "models")], check=True, capture_output=True)
        out = Image.open(target).convert("L")
    out = out.crop((pad * 8, pad * 8, out.width - pad * 8, out.height - pad * 8))
    return out


def sharp_alpha(alpha):
    """Coverage at TEXT_SCALE, white with that alpha: AI-upscaled where it can be."""
    img = Image.fromarray((np.clip(alpha, 0, 1) * 255).astype(np.uint8), "L")
    size = (img.width * TEXT_SCALE, img.height * TEXT_SCALE)
    if UPSCALER:
        # The art's faint speckle (dither, stone showing through) would be
        # upscaled into patterns: below a floor it is cleared first.
        clean = np.where(alpha < 0.18, 0.0, alpha)
        img = Image.fromarray((np.clip(clean, 0, 1) * 255).astype(np.uint8), "L")
        big = ai_upscale(img).resize(size, Image.LANCZOS)
        return white_alpha(np.asarray(big) / 255.0)
    big = img.resize(size, Image.LANCZOS)
    a = np.asarray(big) / 255.0
    lo, hi = 0.04, 0.8
    return white_alpha(np.clip((a - lo) / (hi - lo), 0, 1))


def white_alpha(alpha):
    a = (np.clip(alpha, 0, 1) * 255).astype(np.uint8)
    rgba = np.zeros(a.shape + (4,), np.uint8)
    rgba[..., :3] = 255
    rgba[..., 3] = a
    return Image.fromarray(rgba, "RGBA")


def save_tga(img, name):
    img.save(os.path.join(HERE, name), compression=None)


# The 2001 background's labels: (left, top, right, bottom) in its 800 x 600.
# On the dark ground, light pixels take the patch's dark median; on the stone,
# the patch is copied from (dx, dy) away.
DARK_PATCHES = [
    (648, 22, 728, 47),  # points label
    (55, 86, 155, 113), (55, 191, 155, 217), (55, 318, 155, 345),  # race, class, sex
    (28, 396, 156, 420), (28, 445, 156, 469),  # hair colour, face rows
    (655, 90, 684, 382),  # the + column
    (22, 556, 112, 598), (690, 556, 780, 598),  # cancel, next
]
PLUS_COLUMN = (655, 90, 684, 382)
STONE_PATCHES = [
    ((205, 6, 302, 28), (312, 0)),  # name label
    ((156, 396, 184, 420), (0, 24)), ((156, 445, 184, 469), (0, 24)),  # face rows' + over the wall
] + [((604, 92 + 39 * i, 632, 106 + 39 * i), (0, -19)) for i in range(8)]  # the - column


def clean_background(path):
    img = np.asarray(Image.open(path).convert("RGB")).copy()
    for (x0, y0, x1, y1), (dx, dy) in STONE_PATCHES:
        img[y0:y1, x0:x1] = img[y0 + dy:y1 + dy, x0 + dx:x1 + dx]
    for x0, y0, x1, y1 in DARK_PATCHES:
        patch = img[y0:y1, x0:x1]
        lum = patch.max(2)
        dark = patch[lum <= np.percentile(lum, 50)]
        fill = np.median(dark, 0) if len(dark) else np.zeros(3)
        patch[lum > max(np.percentile(lum, 50) + 12, 30)] = fill
    # The + column's old arrows leave dim specks under that threshold, which
    # show between the attribute rows: that ground is plain black, so all of
    # it goes to the fill.
    x0, y0, x1, y1 = PLUS_COLUMN
    img[y0:y1, x0:x1] = np.median(img[y0:y1, x0:x1].reshape(-1, 3), 0)
    return Image.fromarray(img, "RGB")


def word_alpha_row(buttons, plate_cell, row):
    cell = buttons[row * ROW:(row + 1) * ROW, TEXT_COLUMN * CELL:(TEXT_COLUMN + 1) * CELL]
    a = coverage(cell, plate_cell)
    a[:TOP] = 0
    a[BOTTOM:] = 0
    a[:, :2] = 0
    a[:, -2:] = 0
    return a


def main():
    buttons = load("charbut.tga")
    plate_cell = buttons[PLATE_ROW * ROW:(PLATE_ROW + 1) * ROW, TEXT_COLUMN * CELL:(TEXT_COLUMN + 1) * CELL]

    # Plate: the four states of the empty bottom row.
    plate = Image.open(os.path.join(SRC, "charbut.tga")).convert("RGBA").crop(
        (0, PLATE_ROW * ROW, 4 * CELL, (PLATE_ROW + 1) * ROW))
    save_tga(up(plate), "plate.tga")

    def word_alpha(word):
        r = ROWS[word]
        cell = buttons[r * ROW:(r + 1) * ROW, TEXT_COLUMN * CELL:(TEXT_COLUMN + 1) * CELL]
        a = coverage(cell, plate_cell)
        a[:TOP] = 0
        a[BOTTOM:] = 0
        return a

    glyphs = {}
    for ch, (word, x0, x1) in CUTS.items():
        glyphs[ch] = word_alpha(word)[:, x0:x1]

    # Capitals' and small letters' heights (rows with ink), for scaling.
    def ink_rows(a):
        rows = np.nonzero(a.max(1) > 0.25)[0]
        return rows[0], rows[-1] + 1

    cap_top, base = ink_rows(glyphs["N"])
    x_top, _ = ink_rows(glyphs["n"])
    for cap, small in SCALED.items():
        src = glyphs[small]
        s_top, s_bottom = ink_rows(src)
        factor = (base - cap_top) / max(base - x_top, 1)
        body = src[s_top:s_bottom]
        h = max(1, int(round(body.shape[0] * factor)))
        w = max(1, int(round(body.shape[1] * factor)))
        scaled = np.asarray(Image.fromarray((body * 255).astype(np.uint8)).resize((w, h), Image.LANCZOS)) / 255.0
        out = np.zeros((ROW, w), np.float32)
        top = int(base - (base - x_top) * factor) if s_bottom <= base + 1 else cap_top
        top = max(0, min(ROW - h, top))
        out[top:top + h] = scaled
        glyphs[cap] = out

    # Georgia for what SI never drew, sized to the x-height.
    font_px = int(round((base - x_top) * 1.75))
    try:
        font = ImageFont.truetype("georgia.ttf", font_px)
    except OSError:
        font = ImageFont.load_default()
    for ch in FALLBACK:
        img = Image.new("L", (ROW * 2, ROW), 0)
        d = ImageDraw.Draw(img)
        bbox = d.textbbox((0, 0), ch, font=font, anchor="ls")
        d.text((2 - bbox[0], base), ch, fill=230, font=font, anchor="ls")
        a = np.asarray(img) / 255.0
        cols = np.nonzero(a.max(0) > 0.05)[0]
        glyphs[ch] = a[:, max(cols[0] - 1, 0):cols[-1] + 2] if len(cols) else np.zeros((ROW, SPACE))

    # Atlas: one row, letters side by side with a gap.
    order = sorted(glyphs)
    gap = 2
    width = sum(glyphs[c].shape[1] + gap for c in order)
    atlas = np.zeros((ROW, width), np.float32)
    places = []
    x = 0
    for c in order:
        g = glyphs[c]
        atlas[:, x:x + g.shape[1]] = g
        places.append((c, x, g.shape[1]))
        x += g.shape[1] + gap
    save_tga(sharp_alpha(atlas), "glyphs.tga")

    with open(os.path.join(HERE, "..", "..", "src", "character_creation_glyphs.h"), "w", newline="\n") as h:
        h.write("#pragma once\n\n// Generated by resources/character_creation/make_art.py: where each letter of the\n")
        h.write("// classic lettering sits in glyphs.tga, in art pixels (the atlas is drawn at\n")
        h.write(f"// {TEXT_SCALE}x). Every letter is the full {ROW}-pixel row, so they share a baseline.\n")
        h.write("namespace btui::character_creation_glyphs\n{\nstruct Glyph\n{\n    char letter;\n    int x;\n    int width;\n};\n\n")
        h.write(f"constexpr int kScale = {TEXT_SCALE};\nconstexpr int kRowHeight = {ROW};\nconstexpr int kSpace = {SPACE};\n")
        h.write(f"constexpr int kAtlasWidth = {width};\n\n")
        h.write("constexpr Glyph kGlyphs[] = {\n")
        for c, gx, gw in places:
            lit = "'\\''" if c == "'" else f"'{c}'"
            h.write(f"    {{{lit}, {gx}, {gw}}},\n")
        h.write("};\n}  // namespace btui::character_creation_glyphs\n")

    # Whole words: a row of strips, each trimmed to its ink.
    strips = []
    for word, row in WORD_ROWS.items():
        a = word_alpha_row(buttons, plate_cell, row)
        cols = np.nonzero(a.max(0) > 0.08)[0]
        strips.append((word, a[:, max(cols[0] - 1, 0):cols[-1] + 2]))
    # Packed in rows of at most 1000 art pixels (4000 texture pixels).
    limit = 1000
    lines = [[]]
    used = 0
    for word, a in strips:
        if used + a.shape[1] + 2 > limit:
            lines.append([])
            used = 0
        lines[-1].append((word, a))
        used += a.shape[1] + 2
    words = np.zeros((ROW * len(lines), limit), np.float32)
    word_places = []
    for line, items in enumerate(lines):
        x = 0
        for word, a in items:
            words[line * ROW:(line + 1) * ROW, x:x + a.shape[1]] = a
            word_places.append((word, x, line, a.shape[1]))
            x += a.shape[1] + 2
    save_tga(sharp_alpha(words), "words.tga")
    with open(os.path.join(HERE, "..", "..", "src", "character_creation_glyphs.h"), "a", newline="\n") as h:
        h.write("\n// Whole words as SI drew them, in words.tga (rows of kRowHeight, same scale).\n")
        h.write("namespace btui::character_creation_glyphs\n{\nstruct WordStrip\n{\n    const char* text;\n    int x;\n    int line;\n    int width;\n};\n\n")
        h.write("constexpr WordStrip kWords[] = {\n")
        for word, wx, wl, ww in word_places:
            h.write(f'    {{"{word}", {wx}, {wl}, {ww}}},\n')
        h.write("};\n}  // namespace btui::character_creation_glyphs\n")

    # Attribute words: charstat is 2 columns (normal white, lit yellow) x 8 rows on black.
    stat = load("charstat.TGA")
    save_tga(sharp_alpha(stat.max(2) / 255.0), "stat_words.tga")
    big = load("charcanpro.TGA")
    save_tga(sharp_alpha(big.max(2) / 255.0), "big_words.tga")
    save_tga(up(Image.open(os.path.join(SRC, "statbut.tga")).convert("RGBA")), "stat_buttons.tga")
    if BACKGROUND:
        save_tga(up(clean_background(BACKGROUND)), "background.tga")
    print("glyphs:", "".join(order))


if __name__ == "__main__":
    main()
