"""Builds the character select art from the classic DAoC client files.

    python make_art.py <Shrouded Isles client>/charman <original client>/charman

The original (2001-2002) client's character select is a stone wall and an
archway; Shrouded Isles replaced it with a moonlit hillside. Both have their
words (PLAY, OPTIONS, QUIT, Delete Character) painted in, the original in its
own language on the localised discs that survive.

Writes, next to this script:
  arch.tga      the original background, 1600 x 600 x 2 (upscaled twice,
                Lanczos and a light sharpen), RGBA: its words painted out with
                texture from beside them, and the archway's dark opening
                transparent, so a view can show through it.
  backdrop.tga  the Shrouded Isles background (800 x 600, colour-mapped), its
                words painted out: the night seen through the archway.
  play_word.tga, options_word.tga, quit_word.tga, delchar_word.tga  the
                English words' strips (normal, highlighted, lit, pressed) from
                Shrouded Isles, cut out (alpha).
  realm.tga     the Shrouded Isles realm screen (the knot shield), its note
                about choosing another server painted out, upscaled twice.
  realm_emblems.tga  its emblem panels' strip (Albion, Midgard, Hibernia rows;
                normal, highlighted, lit, pressed), upscaled twice like the
                screen, RGBA: each state only where it differs from the normal
                one (the lit emblem and its glow), with a soft edge, so no box
                shows round it.
  moon_icons.tga  the rested experience icons beside each character, three
                96 x 96 cells (RGBA): the Shrouded Isles moon as a dark new
                moon (no rested bonus), half lit (filling) and full, glowing.
  realm_word.tga  "Choose Realm", which the classic screen never had, made to
                match: Uncial Antiqua (../fonts) letters given the OPTIONS
                strip's own metal (its colours row by row, per state), dark
                outline and halo, in the same four states.
  customize_word.tga  "Customize" (change a character's looks), made the
                same way.
"""
import shutil
import sys
from pathlib import Path

import numpy as np
from collections import deque

from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = Path(__file__).resolve().parent

# Where each word is painted in Main.tga (the same in both), and each state's
# size in its strip.
WORDS = {
    "play_main": (383, 202, 147, 68),
    "options_main": (383, 289, 147, 37),
    "quit_main": (18, 557, 90, 41),
    "delchar_main": (539, 560, 233, 36),
}
# Where the arch's own texture is taken from to paint each word out: rows
# down the pillars for PLAY and OPTIONS (dx, dy, keep the source's light).
# QUIT and Delete Character sit on a floor that brightens towards the arch:
# its grain is taken from just above, its light filled in from around.
ARCH_SOURCE = {
    "play_main": (0, 120, True),
    "options_main": (0, 85, True),
    "quit_main": (0, -42, False),
    "delchar_main": (0, -38, False),
}
MOVED = {"play_main": "play_word", "options_main": "options_word", "quit_main": "quit_word", "delchar_main": "delchar_word"}


def rgb(path):
    return np.asarray(Image.open(path).convert("RGB"), dtype=np.float32)


def dilate(mask, radius):
    out = mask.copy()
    for dy in range(-radius, radius + 1):
        for dx in range(-radius, radius + 1):
            if dx * dx + dy * dy > radius * radius:
                continue
            out |= np.roll(np.roll(mask, dy, 0), dx, 1)
    return out


def word_mask(strip, w, h):
    """Letters and their dark outline: where any lit state differs from normal."""
    normal = strip[0:h, 0:w]
    diff = np.zeros((h, w), dtype=bool)
    for state in range(1, 4):
        diff |= np.abs(strip[state * h:(state + 1) * h, 0:w] - normal).max(axis=2) > 12
    return dilate(diff, 2)


def fill(image, mask, iterations=3000):
    """Paints out `mask` by diffusing the colours around it inwards."""
    out = image.copy()
    known = ~mask
    # Start from the mean of the edge so the diffusion has less to do.
    out[mask] = image[known].mean(axis=0)
    for _ in range(iterations):
        padded = np.pad(out, ((1, 1), (1, 1), (0, 0)), mode="edge")
        average = (padded[:-2, 1:-1] + padded[2:, 1:-1] + padded[1:-1, :-2] + padded[1:-1, 2:]) * 0.25
        out[mask] = average[mask]
    # A little grain, so the patch is not smoother than the art around it.
    rng = np.random.default_rng(7)
    out[mask] += rng.normal(0.0, 1.5, size=(int(mask.sum()), 1))
    return np.clip(out, 0, 255)


def save_tga(array, path, palette_from=None):
    image = Image.fromarray(np.clip(array, 0, 255).astype(np.uint8))
    if palette_from is not None:
        image = image.quantize(palette=palette_from, dither=Image.Dither.FLOYDSTEINBERG)
    image.save(path)


def masks_for(charman, height, width):
    masks, strips = {}, {}
    for name, (x, y, w, h) in WORDS.items():
        strip = rgb(charman / f"{name}.tga")
        strips[name] = strip
        mask = np.zeros((height, width), dtype=bool)
        mask[y:y + h, x:x + w] = word_mask(strip, w, h)
        masks[name] = mask
    return masks, strips


def shift_fill(image, mask, dx, dy):
    """Paints out `mask` with the image's own texture `dx`, `dy` away, then
    softens the seam."""
    out = image.copy()
    ys, xs = np.nonzero(mask)
    sy = np.clip(ys + dy, 0, image.shape[0] - 1)
    sx = np.clip(xs + dx, 0, image.shape[1] - 1)
    out[ys, xs] = image[sy, sx]
    seam = dilate(mask, 2) & ~dilate(~mask, 0) | (dilate(mask, 1) & ~mask) | (mask & ~np.roll(mask, 1, 0)) | (mask & ~np.roll(mask, -1, 0))
    for _ in range(3):
        padded = np.pad(out, ((1, 1), (1, 1), (0, 0)), mode="edge")
        average = (padded[:-2, 1:-1] + padded[2:, 1:-1] + padded[1:-1, :-2] + padded[1:-1, 2:] + out * 4) / 8
        out[seam] = average[seam]
    return out


def box_blur(image, radius):
    out = image.copy()
    for axis in (0, 1):
        padded = np.pad(out, [(radius, radius) if a == axis else (0, 0) for a in range(3)], mode="edge")
        acc = np.cumsum(padded, axis=axis, dtype=np.float64)
        acc = np.concatenate([np.zeros_like(np.take(acc, [0], axis=axis)), acc], axis=axis)
        n = out.shape[axis]
        out = ((np.take(acc, range(2 * radius + 1, 2 * radius + 1 + n), axis=axis)
                - np.take(acc, range(0, n), axis=axis)) / (2 * radius + 1)).astype(np.float32)
    return out


def opening(indexed, seed):
    """The archway's dark opening: the near-black region joined to `seed`."""
    rgbv = np.asarray(indexed.convert("RGB")).astype(int)
    dark = rgbv.max(axis=2) <= 12
    dark |= np.asarray(indexed) == np.asarray(indexed)[seed]
    h, w = dark.shape
    seen = np.zeros_like(dark)
    queue = deque([seed])
    seen[seed] = True
    while queue:
        y, x = queue.popleft()
        for ny, nx in ((y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)):
            if 0 <= ny < h and 0 <= nx < w and dark[ny, nx] and not seen[ny, nx]:
                seen[ny, nx] = True
                queue.append((ny, nx))
    return seen


def made_word(si, text, out_name):
    """A word the classic screen never had, in the painted words' style, four
    states stacked."""
    options = rgb(si / "options_main.tga")
    _, _, w0, h0 = WORDS["options_main"]
    # Capitals, as the painted words are, drawn three times over and thinned
    # to their light strokes, then brought down to size.
    scale = 3
    font = ImageFont.truetype(str(HERE.parent / "fonts" / "UncialAntiqua-Regular.ttf"), 27 * scale)
    left, top, right, bottom = font.getbbox(text)
    width, height = (right - left) // scale + 14, h0
    big = Image.new("L", (width * scale, height * scale), 0)
    ImageDraw.Draw(big).text((7 * scale - left, (height * scale - (bottom - top)) // 2 - top), text, font=font,
                             fill=255)
    big = big.filter(ImageFilter.MinFilter(3))
    glyphs = big.resize((width, height), Image.LANCZOS)
    fill = np.asarray(glyphs, dtype=np.float32) / 255.0
    ring = np.asarray(glyphs.filter(ImageFilter.MaxFilter(5)), dtype=np.float32) / 255.0
    halo = np.asarray(glyphs.filter(ImageFilter.MaxFilter(7)).filter(ImageFilter.GaussianBlur(2.0)),
                      dtype=np.float32) / 255.0
    rows = np.nonzero(fill.max(axis=1) > 0.3)[0]
    g0, g1 = rows[0], rows[-1]
    out = np.zeros((height * 4, width, 4), dtype=np.float32)
    for state in range(4):
        strip = options[state * h0:(state + 1) * h0, 0:w0]
        lum = strip.max(axis=2)
        # The metal: each row's bright (letter) pixels; the outline: its dark
        # grey ring.
        metal, edge = [], []
        for r in range(h0):
            bright = strip[r][lum[r] > 110]
            metal.append(bright.mean(axis=0) if len(bright) else None)
            mid = strip[r][(lum[r] > 35) & (lum[r] <= 90)]
            edge.append(mid.mean(axis=0) if len(mid) else None)
        def filled(values):
            known = [i for i, v in enumerate(values) if v is not None]
            return np.array([values[min(known, key=lambda k: abs(k - i))] for i in range(len(values))])
        metal, edge = filled(metal), filled(edge)
        mrows = [i for i in range(h0) if lum[i].max() > 110]
        m0, m1 = mrows[0], mrows[-1]
        # Stretch the letters' metal over this word's letter rows.
        t = np.clip((np.arange(height) - g0) / max(1, g1 - g0), 0, 1)
        colour_rows = metal[np.clip(np.round(m0 + t * (m1 - m0)).astype(int), 0, h0 - 1)]
        ring_colour = np.median(edge[m0:m1 + 1], axis=0)
        # Metal where the letters are, the darker grey ring round them, and
        # past that a soft black halo.
        ring_only = np.clip(ring - fill, 0, 1)
        weight = np.maximum(fill + ring_only, 1e-4)[..., None]
        rgb_out = (fill[..., None] * colour_rows[:, None, :] +
                   ring_only[..., None] * (ring_colour * 0.55)[None, None, :]) / weight
        rgb_out *= np.clip(fill + ring_only, 0, 1)[..., None]
        alpha = np.maximum(np.maximum(fill, ring), halo * 0.75)
        out[state * height:(state + 1) * height, :, :3] = rgb_out
        out[state * height:(state + 1) * height, :, 3] = alpha * 255
    Image.fromarray(np.clip(out, 0, 255).astype(np.uint8), "RGBA").save(HERE / out_name)


# The moon in Main.tga: centre and radius.
MOON = (677.0, 78.0, 49.0)
MOON_CELL = 96


def moon_icons(si):
    """New, half and full moon icons cut from the classic background's moon."""
    art = rgb(si / "Main.tga")
    cx, cy, r = MOON
    pad = 12
    x0, y0 = int(cx - r - pad), int(cy - r - pad)
    size = int(2 * (r + pad))
    crop = art[y0:y0 + size, x0:x0 + size]
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32) + 0.5
    dx, dy = xx - (cx - x0), yy - (cy - y0)
    dist = np.sqrt(dx * dx + dy * dy)
    disc = np.clip(r - dist + 0.5, 0, 1)
    # Lift the moon a little and grey it (the art's is dim and has a cloud band).
    lum = crop.mean(axis=2, keepdims=True)
    surface = np.clip((crop * 0.35 + lum * 0.65) * 1.35 + 18, 0, 255)
    # Lit share across the disc: a soft terminator down the middle for the half moon.
    half = np.clip((dx + 1.5) / 3.0, 0, 1)
    rim = np.clip(1.0 - np.abs(dist - (r - 1.0)) / 1.6, 0, 1) * disc
    halo = np.clip(1.0 - (dist - r) / pad, 0, 1) ** 2 * (dist > r - 1)
    cells = []
    for lit, glow in ((0.0, 0.0), (half, 0.0), (1.0, 1.0)):
        light = 0.16 + 0.84 * lit
        colour = surface * light[..., None] if isinstance(light, np.ndarray) else surface * light
        # A pale rim keeps the dark side readable against the wall.
        colour = colour * (1 - rim[..., None] * 0.6) + np.array([150, 150, 160]) * rim[..., None] * 0.6
        alpha = disc
        rgba = np.zeros((size, size, 4), dtype=np.float32)
        rgba[..., :3] = colour
        rgba[..., 3] = alpha * 255
        # Outside the disc: the full moon's silver glow, else a dark shadow.
        outside = 1 - disc
        if glow:
            g = halo * 0.55
            rgba[..., :3] = rgba[..., :3] * disc[..., None] + np.array([215, 220, 235]) * outside[..., None]
            rgba[..., 3] = np.maximum(rgba[..., 3], g * outside * 255)
        else:
            g = halo * 0.6
            rgba[..., 3] = np.maximum(rgba[..., 3], g * outside * 255)
        cell = Image.fromarray(np.clip(rgba, 0, 255).astype(np.uint8), "RGBA").resize((MOON_CELL, MOON_CELL), Image.LANCZOS)
        cells.append(cell)
    strip = Image.new("RGBA", (MOON_CELL * 3, MOON_CELL), (0, 0, 0, 0))
    for i, cell in enumerate(cells):
        strip.paste(cell, (i * MOON_CELL, 0))
    strip.save(HERE / "moon_icons.tga")


def main():
    si = Path(sys.argv[1])
    original = Path(sys.argv[2])

    # Shrouded Isles: the backdrop and the English words.
    si_art = rgb(si / "Main.tga")
    height, width = si_art.shape[:2]
    masks, strips = masks_for(si, height, width)
    every = masks["quit_main"] | masks["delchar_main"] | masks["play_main"] | masks["options_main"]
    save_tga(fill(si_art, dilate(every, 3)), HERE / "backdrop.tga", palette_from=Image.open(si / "Main.tga"))
    for name, out_name in MOVED.items():
        x, y, w, h = WORDS[name]
        strip = strips[name]
        mask = masks[name][y:y + h, x:x + w].astype(np.float32)
        # Feathered edge: a soft one-pixel falloff around the outline.
        padded = np.pad(mask, 1, mode="edge")
        soft = (padded[:-2, 1:-1] + padded[2:, 1:-1] + padded[1:-1, :-2] + padded[1:-1, 2:] + mask * 4) / 8
        rgba = np.zeros((h * 4, w, 4), dtype=np.float32)
        for state in range(4):
            rgba[state * h:(state + 1) * h, :, :3] = strip[state * h:(state + 1) * h, 0:w]
            rgba[state * h:(state + 1) * h, :, 3] = soft * 255
        Image.fromarray(rgba.astype(np.uint8), "RGBA").save(HERE / f"{out_name}.tga")

    made_word(si, "CHOOSE REALM", "realm_word.tga")
    made_word(si, "CUSTOMIZE", "customize_word.tga")
    moon_icons(si)

    # The original: the arch, its words painted out, its opening see-through.
    indexed = Image.open(original / "Main.tga")
    arch = rgb(original / "Main.tga")
    arch_masks, _ = masks_for(original, height, width)
    for name, (dx, dy, keep_light) in ARCH_SOURCE.items():
        # On the floor, room for the letters' glow too, so none of it is left
        # to light the fill; only the letters are repainted, not their box.
        mask = dilate(arch_masks[name], 2 if keep_light else 5)
        shifted = shift_fill(arch, mask, dx, dy)
        if keep_light:
            arch = shifted
        else:
            light = fill(arch, dilate(mask, 1))
            grain = shifted - box_blur(shifted, 5)
            arch[mask] = np.clip(light[mask] + grain[mask], 0, 255)
    hole = opening(indexed, (300, 650))
    alpha = np.where(hole, 0.0, 255.0)
    big = (width * 2, height * 2)
    colour = Image.fromarray(np.clip(arch, 0, 255).astype(np.uint8)).resize(big, Image.LANCZOS)
    colour = colour.filter(ImageFilter.UnsharpMask(radius=1.2, percent=40, threshold=2))
    # Half a pixel of softness along the opening's edge.
    mask = Image.fromarray(alpha.astype(np.uint8)).resize(big, Image.LANCZOS).filter(ImageFilter.GaussianBlur(0.6))
    rgba = colour.convert("RGBA")
    rgba.putalpha(mask)
    rgba.save(HERE / "arch.tga")

    # The realm screen: its note about choosing another server (not so on
    # Blackthorn) painted out, upscaled twice; its emblems strip as it is.
    realm = rgb(si / "chooserealm.tga")
    note = np.zeros((height, width), dtype=bool)
    note[538:598, 140:670] = realm[538:598, 140:670].max(axis=2) > 50
    realm = fill(realm, dilate(note, 3))
    big_realm = Image.fromarray(np.clip(realm, 0, 255).astype(np.uint8)).resize(big, Image.LANCZOS)
    big_realm = big_realm.filter(ImageFilter.UnsharpMask(radius=1.2, percent=40, threshold=2))
    big_realm.quantize(colors=256, dither=Image.Dither.FLOYDSTEINBERG).save(HERE / "realm.tga")
    strip = rgb(si / "chooserealm_but.TGA")
    rgba = np.zeros(strip.shape[:2] + (4,), dtype=np.float32)
    rgba[..., :3] = strip
    for top, h, w in ((0, 101, 118), (101, 105, 83), (206, 105, 88)):
        normal = strip[top:top + h, 0:w]
        for state in range(4):
            cell = strip[top:top + h, state * w:(state + 1) * w]
            changed = np.abs(cell - normal).max(axis=2) > 10
            # Drop specks: shrink by a pixel first (the soft edge grows it back).
            changed = ~dilate(~changed, 1)
            soft = Image.fromarray((dilate(changed, 3) * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(2.0))
            alpha = np.asarray(soft, dtype=np.float32)
            # Nothing at the cell's own edge, where filtering meets the next.
            alpha[:2, :] = alpha[-2:, :] = 0
            alpha[:, :2] = alpha[:, -2:] = 0
            rgba[top:top + h, state * w:(state + 1) * w, 3] = alpha
    big_strip = Image.fromarray(np.clip(rgba, 0, 255).astype(np.uint8), "RGBA")
    big_strip = big_strip.resize((big_strip.width * 2, big_strip.height * 2), Image.LANCZOS)
    big_strip.save(HERE / "realm_emblems.tga")


if __name__ == "__main__":
    main()
