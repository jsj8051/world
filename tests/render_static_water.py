"""Render measured bed changes and annual channel flow from --static-water-audit."""

import argparse
import csv
import ctypes as c
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from render_static_terrain import cell_colors, render_maps


WATER = (0, 102, 164)
LAKE = (31, 165, 203)
CUT = (161, 69, 24)
FILL = (82, 80, 164)
REGIONAL_MIN_FLOW = 100
GLOBAL_MIN_FLOW = 300


def blend(first, second, weight):
    return tuple(round(a + (b - a) * weight) for a, b in zip(first, second))


def read_fields(path, native):
    terrain = cell_colors(path, native)
    beds = {}
    segments = []
    with path.open(encoding="utf-8-sig") as source:
        for row in csv.DictReader(source):
            cell = int(row["h3"], 16)
            height = float(row["staticM"])
            tint = terrain[cell][1]
            if height > 0:
                tint = blend(tint, (250, 245, 225), 0.50)
            delta = height - float(row["initialM"])
            change = blend(tint, (252, 249, 238), 0.56) if height > 0 else tint
            if abs(delta) > 0.01:
                intensity = min(1, 0.25 + 0.75 * math.log1p(abs(delta)) / math.log(81))
                change = blend(change, CUT if delta < 0 else FILL, intensity)
            is_lake = int(row["lake"]) >= 0
            beds[cell] = (change, LAKE if is_lake else tint)
            segments.append((float(row["lngDeg"]), float(row["latDeg"]), int(row["downstream"]),
                             float(row["flowM3s"]), is_lake))
    return beds, segments


def region(colors, native, west, north, span, width=1800, height=1200):
    scale = width / span
    maps = [Image.new("RGB", (width, height)) for _ in range(2)]
    left, right = [image.load() for image in maps]
    point = (c.c_double * 2)()
    key = c.c_uint64()
    lng = [math.radians(west + (x + 0.5) / scale) for x in range(width)]
    for y in range(height):
        point[0] = math.radians(north - (y + 0.5) / scale)
        for x, longitude in enumerate(lng):
            point[1] = longitude
            if native.latLngToCell(point, 4, c.byref(key)):
                raise ValueError("Invalid map position")
            left[x, y], right[x, y] = colors[key.value]
    return maps


def draw_rivers(image, segments, west, north, span, minimum):
    pen = ImageDraw.Draw(image)
    scale = image.width / span
    for lon, lat, target, flow, lake in segments:
        if target < 0 or flow < minimum or lake:
            continue
        x = (lon - west) * scale
        y = (north - lat) * scale
        other_lon, other_lat = segments[target][:2]
        dx = ((other_lon - lon + 180) % 360 - 180) * scale
        dy = (lat - other_lat) * scale
        size = max(1, round((math.log10(flow) - 0.6) * (1.9 if span < 360 else 0.79)))
        for start in (x, x - 360 * scale, x + 360 * scale):
            if -abs(dx) <= start <= image.width + abs(dx) and -abs(dy) <= y <= image.height + abs(dy):
                pen.line((start, y, start + dx, y + dy), fill=WATER, width=size)


def comparison(maps, seed):
    chart = Image.new("RGB", (1920, 840), "#f6f5ef")
    draw = ImageDraw.Draw(chart)

    def label(x, y, text, size, bold=False, anchor="lm"):
        font = ImageFont.truetype("msyhbd.ttc" if bold else "msyh.ttc", size)
        draw.text((x, y), text, fill="#163345", font=font, anchor=anchor)

    label(44, 50, "河谷与水系", 38, True)
    label(1876, 50, f"种子 {seed}     /     H3 RES 4     /     12°E – 60°E    12°S – 20°N", 22, anchor="rm")
    for x, title, layer in zip((44, 976), ("地表高程变化", "代表年河流与年末湖面"), maps):
        label(x, 110, title, 25, True)
        chart.paste(layer.resize((900, 600), Image.Resampling.LANCZOS), (x, 144))
    for x, color, text in [(44, CUT, "下切"), (190, FILL, "抬升"), (976, WATER, "河流"), (1120, LAKE, "湖泊")]:
        draw.rounded_rectangle((x, 783, x + 32, 799), radius=3, fill=color)
        label(x + 46, 790, text, 22)
    label(940, 790, "颜色越深，高程变化越大", 20, anchor="rm")
    label(1876, 790, f"线宽按年均流量分级，从 {REGIONAL_MIN_FLOW} m³/s 起显示", 20, anchor="rm")
    return chart


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("csv", type=Path)
    parser.add_argument("seed", type=int)
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    args.directory.mkdir(exist_ok=True, parents=True)
    h3 = c.CDLL(str(Path(__file__).resolve().parents[1] / "native" / "h3" / "h3.dll"))
    fields, reaches = read_fields(args.csv, h3)
    overview = render_maps(fields, h3)[1]
    draw_rivers(overview, reaches, -180, 90, 360, GLOBAL_MIN_FLOW)
    overview.save(args.directory / f"water-{args.seed}.png")
    panels = region(fields, h3, 12, 20, 48)
    draw_rivers(panels[1], reaches, 12, 20, 48, REGIONAL_MIN_FLOW)
    comparison(panels, args.seed).save(args.directory / f"valleys-{args.seed}.png")
