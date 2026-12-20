"""Compare paired res4 exports from --static-landscape-audit on identical grids."""

import argparse
import csv
import ctypes as c
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from render_static_terrain import cell_colors, render_maps, tint
from render_static_water import GLOBAL_MIN_FLOW, LAKE, blend, draw_rivers, region


PAPER = "#f6f4ed"
INK = "#15354a"
CAPACITY = [(0, "#dbd3c0"), (0.1, "#ebca86"), (0.5, "#92c49d"),
            (1, "#339683"), (1.5, "#085963")]
MIN_FLOW = 100
SEA = "#cfdfeb"


def read_world(path, h3):
    relief = cell_colors(path, h3)
    settlement = {}
    channels = []
    with path.open(encoding="utf-8-sig") as source:
        for row in csv.DictReader(source):
            key = int(row["h3"], 16)
            lake = int(row["lake"]) >= 0
            land = float(row["staticM"]) > 0
            color = relief[key][1]
            if land:
                color = blend(color, (253, 246, 225), 0.13)
            relief[key] = LAKE if lake else color
            density = float(row["peoplePerKm2"])
            settlement[key] = next(v for k, v in reversed(CAPACITY) if density >= k) if land and not lake else SEA
            channels.append((float(row["lngDeg"]), float(row["latDeg"]), int(row["downstream"]),
                             float(row["flowM3s"]), lake))
    return relief, settlement, channels


def pair(left, right):
    if left.keys() != right.keys():
        raise ValueError("Different H3 cells")
    return {k: (value, right[k]) for k, value in left.items()}


def label(draw, x, y, text, size=22, bold=False, anchor="lm"):
    font = ImageFont.truetype("msyhbd.ttc" if bold else "msyh.ttc", size)
    draw.text((x, y), text, font=font, fill=INK, anchor=anchor)


def header(seed, title, height):
    chart = Image.new("RGB", (1920, height), PAPER)
    draw = ImageDraw.Draw(chart)
    label(draw, 40, 48, title, 36, True)
    label(draw, 1880, 48, f"EARTHLIKE    /    H3 RES 4    /    种子 {seed}", anchor="rm")
    draw.line((40, 88, 1880, 88), fill="#bccac6", width=2)
    for x, caption in [(40, "固定海岸"), (980, "区域地形")]:
        label(draw, x, 124, caption, 25, True)
    return chart, draw


def compare_regions(worlds, native, seed):
    colors = pair(*(w[0] for w in worlds))
    chart, draw = header(seed, "山系、海岸与河网", 1500)
    for row, (west, north, caption) in enumerate([
        (96, 0, "96°E – 144°E     32°S – 0°"),
        (12, 20, "12°E – 60°E     12°S – 20°N"),
    ]):
        maps = region(colors, native, west, north, 48)
        top = 152 + row * 650
        for x, layer, world in zip((40, 980), maps, worlds):
            draw_rivers(layer, world[2], west, north, 48, MIN_FLOW)
            label(draw, x + 900, top - 27, caption, 19, anchor="rm")
            chart.paste(layer.resize((900, 600), Image.Resampling.LANCZOS), (x, top))
    label(draw, 40, 1450, "海拔（米）", 21, True)
    for i, z in enumerate([-4000, -500, 0, 200, 500, 900, 1500, 2400, 3400, 5700]):
        x = 172 + i * 100
        color = tint(z if z != 0 else 0.01)
        draw.rectangle((x, 1430, x + 99, 1449), fill=blend(color, (253, 246, 225), 0.13) if z >= 0 else color)
        label(draw, x + 50, 1470, str(z), 18, anchor="mm")
    label(draw, 1880, 1450, f"蓝线为年均流量 ≥ {MIN_FLOW} m³/s 的河段，青色为年末湖面", anchor="rm")
    return chart


def compare_settlement(worlds, native, seed):
    colors = pair(*(w[1] for w in worlds))
    # H3 lookup writes RGB tuples into pixel buffers.
    palette = {s: tuple(bytes.fromhex(s[1:])) for s in [SEA] + [v for _, v in CAPACITY]}
    pixels = {k: (palette[a], palette[b]) for k, (a, b) in colors.items()}
    chart, draw = header(seed, "村庄人口承载密度", 700)
    for x, layer in zip((40, 980), render_maps(pixels, native, 1800)):
        chart.paste(layer.resize((900, 450), Image.Resampling.LANCZOS), (x, 152))
    label(draw, 40, 650, "人 / km²", 22, True)
    for i, ((_, color), caption) in enumerate(zip(CAPACITY, ["< 0.1", "0.1 – 0.5", "0.5 – 1", "1 – 1.5", "≥ 1.5"])):
        x = 190 + i * 220
        draw.rectangle((x, 638, x + 48, 662), fill=color)
        label(draw, x + 60, 650, caption, 21)
    label(draw, 1880, 650, "按游戏内群系、温度、降水和水源距离计算", anchor="rm")
    return chart


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("fixed", type=Path)
    parser.add_argument("regional", type=Path)
    parser.add_argument("seed", type=int)
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    args.directory.mkdir(exist_ok=True, parents=True)
    h3 = c.CDLL(str(Path(__file__).resolve().parents[1] / "native" / "h3" / "h3.dll"))
    worlds = [read_world(path, h3) for path in (args.fixed, args.regional)]
    compare_regions(worlds, h3, args.seed).save(args.directory / f"regions-{args.seed}.png")
    compare_settlement(worlds, h3, args.seed).save(args.directory / f"settlement-{args.seed}.png")
    maps = render_maps(pair(*(w[0] for w in worlds)), h3)
    for mode, world, layer in zip(("fixed", "regional"), worlds, maps):
        draw_rivers(layer, world[2], -180, 90, 360, GLOBAL_MIN_FLOW)
        layer.save(args.directory / f"{mode}-{args.seed}.png")
