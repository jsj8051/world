"""Compare continental silhouettes at the same scale in a Mollweide projection."""

import math
import struct
from functools import lru_cache

from PIL import Image, ImageChops, ImageDraw

PAPER = "#f5f4ee"
INK = "#14394b"
SUB = "#476574"
COLORS = ["#143b55", "#33718a", "#52999e", "#e3cd91", "#c4ab72", "#a9895e"]
WIDTH, HEIGHT = 800, 400


@lru_cache
def projection_rows():
    # A horizontal scanline covers all longitudes. Invert y = sin(theta)
    # at its centre, then look up the source row in the equirectangular raster.
    rows = []
    for y in range(HEIGHT):
        theta = math.asin(1 - 2 * (y + .5) / HEIGHT)
        latitude = math.asin((2 * theta + math.sin(2 * theta)) / math.pi)
        source_y = int(480 * (.5 - latitude / math.pi))
        span = round(WIDTH * math.cos(theta))
        rows.append((source_y, span))
    return rows


def silhouette(path):
    heights = struct.unpack("<460800h", path.read_bytes())
    bands = bytes(0 if h < -1500 else 1 if h < -300 else 2 if h <= 0 else
                  3 if h < 900 else 4 if h < 1800 else 5 for h in heights)
    field = Image.frombytes("P", (960, 480), bands)
    field.putpalette(b"".join(bytes.fromhex(c[1:]) for c in COLORS))
    field = ImageChops.offset(field.convert("RGB"), -117, 0)
    globe = Image.new("RGB", (WIDTH, HEIGHT), PAPER)
    for y, (source_y, span) in enumerate(projection_rows()):
        row = field.crop((0, source_y, 960, source_y + 1)).resize((span, 1), Image.Resampling.LANCZOS)
        globe.paste(row, ((WIDTH - span) // 2, y))
    return globe


def render_coast_sheet(output, keys, runs, title, font):
    column, line = WIDTH + 52, HEIGHT + 122
    sheet = Image.new("RGB", (column * len(runs), line * len(keys) + 122), PAPER)
    draw = ImageDraw.Draw(sheet)
    draw.text((26, 18), f"{title}   /   大陆与浅海", INK, font(34, True))
    draw.text((26, 74), "等面积投影     深蓝为深海，青色为浅海，陆地随海拔升高加深", SUB, font(20, False))
    for index, (label, folder, rows) in enumerate(runs):
        x = column * index + 26
        for j, key in enumerate(keys):
            y = 120 + j * line
            layout, seed = key
            data = rows[key]
            draw.line((x, y, x + WIDTH, y), "#c1ccc8", 2)
            draw.text((x, y + 10), f"{label}    ·    种子 {seed}", INK, font(23, True))
            draw.text((x + WIDTH, y + 12), f"陆地 {data['landPct']:.2f}%", SUB, font(20, False), anchor="rt")
            sheet.paste(silhouette(folder / f"{layout}-{seed}.i16"), (x, y + 52))
            summary = (f"狭长陆地 {data['narrowLandKm2'] / 10000:.0f} 万 km²     "
                       f"狭长海域 {data['inletKm2'] / 10000:.0f} 万 km²     "
                       f"中小岛屿 {data['regionalIslands']:.0f} 座")
            draw.text((x + WIDTH // 2, y + HEIGHT + 72), summary, SUB, font(20, False), anchor="mt")
    sheet.quantize(colors=192, dither=Image.Dither.NONE).save(output / f"{keys[0][0]}-coasts.png")
