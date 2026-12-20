"""Paired H3 res4 climate maps from --static-climate-audit (Pillow, Windows)."""

import argparse
import csv
import ctypes as c
from pathlib import Path

from PIL import Image, ImageDraw

from render_static_landscape import CAPACITY, PAPER, label, pair
from render_static_terrain import render_maps
from render_static_water import region

SEA = "#cbdce6"
LAKE = "#449ab3"
RAIN = [(0, "#aa5931"), (200, "#e09351"), (400, "#f5d69c"), (600, "#e3e6b0"),
        (800, "#90c7ac"), (1000, "#3baba9"), (1300, "#26759d"), (1800, "#273e77")]
BIOMES = [
    ("沙漠", "#d59a55", ("HotDesert", "ColdDesertKoppen")),
    ("半干旱草原", "#ecd190", ("HotSteppe", "ColdSteppe")),
    ("热带稀树草原", "#b0bd61", ("TropicalSavanna",)),
    ("雨林与季风林", "#006557", ("TropicalRainforest", "TropicalMonsoon")),
    ("湿润亚热带", "#56aa78", ("HumidSubtropical", "MonsoonSubtropical")),
    ("地中海型", "#b67969", ("MediterraneanHot", "MediterraneanCool")),
    ("温带海洋性", "#89bcba", ("Oceanic",)),
    ("大陆性", "#7085a7", ("ContinentalHot", "ContinentalWarm", "ContinentalDry")),
    ("亚寒带", "#595479", ("Subarctic",)),
    ("冰原与苔原", "#f8fbff", ("IceCap", "Tundra")),
]


def rgb(color):
    return tuple(bytes.fromhex(color[1:]))


def category(scale, value):
    return next(color for threshold, color in reversed(scale) if value >= threshold)


def read_fields(path):
    by_type = {name: color for _, color, names in BIOMES for name in names}
    palette = {rgb_code: rgb(rgb_code) for rgb_code in
               [SEA, LAKE, *by_type.values(), *(color for _, color in RAIN + CAPACITY)]}
    layers = [{}, {}, {}]
    with path.open(encoding="utf-8-sig") as source:
        for row in csv.DictReader(source):
            key = int(row["h3"], 16)
            if row["biome"]:
                colors = (category(RAIN, float(row["rainMm"])), by_type[row["biome"]],
                          category(CAPACITY, float(row["peoplePerKm2"])))
            else:
                colors = (SEA if float(row["heightM"]) <= 0 else LAKE,) * 3
            for layer, color in zip(layers, colors):
                layer[key] = palette[color]
    return layers


def chart(seed, title, height):
    page = Image.new("RGB", (1920, height), PAPER)
    pen = ImageDraw.Draw(page)
    label(pen, 40, 49, title, 36, True)
    label(pen, 1880, 49, f"EARTHLIKE    /    H3 RES 4    /    种子 {seed}", anchor="rm")
    pen.line((40, 88, 1880, 88), fill="#bccac6", width=2)
    for x, caption in [(40, "原有气候"), (980, "地形气候")]:
        label(pen, x, 122, caption, 25, True)
    return page, pen


def panels(page, maps, y, height=450):
    for x, layer in zip((40, 980), maps):
        page.paste(layer.resize((900, height), Image.Resampling.LANCZOS), (x, y))


def legend(pen, y, entries):
    for i, (text, color) in enumerate(entries):
        x = 40 + round(1840 * i / len(entries))
        pen.rectangle((x, y - 11, x + 32, y + 11), fill=color, outline="#aabcb9")
        label(pen, x + 44, y, text, 19)


def climate_chart(layers, native, seed):
    page, pen = chart(seed, "同一地形下的降水与气候群系", 1250)
    for x in (940, 1880):
        label(pen, x, 124, "年降水量（毫米）", 21, anchor="rm")
        label(pen, x, 702, "陆地气候群系", 21, anchor="rm")
    for x, name in [(40, "原有气候"), (980, "地形气候")]:
        label(pen, x, 702, name, 25, True)
    panels(page, render_maps(layers[0], native, 1800), 152)
    legend(pen, 635, [(f"≥ {value}" if i == len(RAIN) - 1 else f"{value} – {RAIN[i + 1][0]}", color)
                      for i, (value, color) in enumerate(RAIN)])
    panels(page, render_maps(layers[1], native, 1800), 732)
    legend(pen, 1216, [(name, color) for name, color, _ in BIOMES])
    return page


def settlement_chart(layers, native, seed):
    page, pen = chart(seed, "村庄人口承载密度", 1400)
    for x in (940, 1880):
        label(pen, x, 124, "全球    /    人 / km²", 21, anchor="rm")
        label(pen, x, 740, "100°W – 10°W    5°S – 55°N", 20, anchor="rm")
    panels(page, render_maps(layers[2], native, 1800), 152)
    legend(pen, 644, list(zip(["< 0.1", "0.1 – 0.5", "0.5 – 1", "1 – 1.5", "≥ 1.5"],
                               [color for _, color in CAPACITY])))
    pen.line((40, 695, 1880, 695), fill="#bccac6", width=2)
    for x, caption in [(40, "原有气候"), (980, "地形气候")]:
        label(pen, x, 738, caption, 25, True)
    panels(page, region(layers[2], native, -100, 55, 90), 766, 600)
    return page


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("source", type=Path)
    parser.add_argument("seed", type=int)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    args.output.mkdir(exist_ok=True, parents=True)
    h3 = c.CDLL(str(Path(__file__).resolve().parents[1] / "native" / "h3" / "h3.dll"))
    before, after = [read_fields(args.source / f"{name}-{args.seed}.csv")
                     for name in ("Standard", "TerrainDriven")]
    comparison = [pair(a, b) for a, b in zip(before, after)]
    climate_chart(comparison, h3, args.seed).save(args.output / f"climate-{args.seed}.png")
    settlement_chart(comparison, h3, args.seed).save(args.output / f"settlement-{args.seed}.png")
