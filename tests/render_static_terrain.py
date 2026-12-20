"""Plot H3 res4 elevation CSVs from --static-terrain-audit on the same scale (Pillow, Windows)."""

import argparse
import csv
import ctypes as c
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


STOPS = [
    (-6000, "102843"), (-4000, "194664"), (-1800, "2e7391"), (-200, "60acbd"),
    (0, "a4d7d9"), (0.0001, "548365"), (200, "92b478"), (500, "c0c881"),
    (900, "ead397"), (1500, "d29d64"), (2400, "a46242"), (3400, "7f4b3c"),
    (4500, "c4afa2"), (5700, "faf8f4"),
]
COLORS = [(z, bytes.fromhex(color)) for z, color in STOPS]


def tint(height, light=1):
    previous, start = COLORS[0]
    for level, end in COLORS[1:]:
        if height <= level:
            fraction = max(0, (height - previous) / (level - previous))
            break
        previous, start = level, end
    else:
        fraction = 1
    return tuple(min(255, round(light * (a + fraction * (b - a)))) for a, b in zip(start, end))


def cell_colors(path, h3):
    with path.open(encoding="utf-8-sig") as source:
        cells = {int(row["h3"], 16): tuple(map(float, (row["latDeg"], row["lngDeg"],
                                                      row["initialM"], row["staticM"])))
                 for row in csv.DictReader(source)}
    result = {}
    disk = (c.c_uint64 * 7)()
    for key, (lat, lon, initial, terrain) in cells.items():
        if h3.gridDisk(c.c_uint64(key), 1, disk):
            raise ValueError(f"Invalid H3 cell {key:x}")
        # Northwest illumination based on the slope between adjacent centers.
        gradients = [0.0, 0.0]
        for other in disk:
            if not other or other == key:
                continue
            y, x, a, b = cells[other]
            if (terrain > 0) != (b > 0):
                continue
            dx = ((x - lon + 180) % 360 - 180) * math.cos(math.radians(lat))
            dy = y - lat
            direction = (dx - dy) / max(1e-6, math.hypot(dx, dy))
            gradients[0] += (a - initial) * direction
            gradients[1] += (b - terrain) * direction
        contrast, span = (0.30, 1100) if terrain > 0 else (0.12, 3800)
        result[key] = tuple(tint(z, 1 + contrast * math.tanh(g / span))
                            for z, g in zip((initial, terrain), gradients))
    return result


def render_maps(colors, h3, width=2400):
    height = width // 2
    images = [Image.new("RGB", (width, height)) for _ in range(2)]
    left, right = [image.load() for image in images]
    coords = (c.c_double * 2)()
    index = c.c_uint64()
    longitudes = [(x + 0.5) * math.tau / width - math.pi for x in range(width)]
    for y in range(height):
        coords[0] = math.pi * (0.5 - (y + 0.5) / height)
        for x, lng in enumerate(longitudes):
            coords[1] = lng
            if h3.latLngToCell(coords, 4, c.byref(index)):
                raise ValueError("Cannot locate pixel")
            left[x, y], right[x, y] = colors[index.value]
    return images


def comparison(images, seed):
    chart = Image.new("RGB", (1920, 694), "#f4f3ec")
    draw = ImageDraw.Draw(chart)
    ink = "#183747"

    def label(x, y, text, size, bold=False, anchor="lm"):
        font = ImageFont.truetype("msyhbd.ttc" if bold else "msyh.ttc", size)
        draw.text((x, y), text, fill=ink, font=font, anchor=anchor)

    label(36, 47, "同一片大陆的两种地形", 36, True)
    label(1884, 48, f"EARTHLIKE    /    H3 RES 4    /    SEED {seed}", 21, anchor="rm")
    for x, title, image in zip((36, 972), ("初始地表 · 第 0 轮", "静态地形 · 一次生成"), images):
        label(x, 106, title, 24, True)
        chart.paste(image.resize((912, 456), Image.Resampling.LANCZOS), (x, 134))
    label(36, 638, "海拔（米）", 21, True)
    levels = [-6000, -4000, -1800, -200, 0, 200, 500, 900, 1500, 2400, 3400, 4500, 5700]
    for i, z in enumerate(levels):
        x = 190 + i * 130
        draw.rectangle((x, 618, x + 129, 639), fill=tint(z if z != 0 else 0.01))
        label(x + 65, 660, str(z), 17, anchor="mm")
    return chart


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("csv", type=Path)
    parser.add_argument("seed", type=int)
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    args.directory.mkdir(exist_ok=True, parents=True)
    native = c.CDLL(str(Path(__file__).resolve().parents[1] / "native" / "h3" / "h3.dll"))
    maps = render_maps(cell_colors(args.csv, native), native)
    maps[1].save(args.directory / f"static-{args.seed}.png")
    comparison(maps, args.seed).save(args.directory / f"comparison-{args.seed}.png")
