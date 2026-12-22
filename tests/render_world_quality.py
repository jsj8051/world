"""Render terrain, drainage and climate maps and review an offline --world-quality run."""

import argparse
import csv
import math
import struct
from functools import lru_cache
from pathlib import Path
from statistics import median

from PIL import Image, ImageChops, ImageColor, ImageDraw, ImageFilter, ImageFont

from render_world_climate import render_climate_sheet
from render_world_coasts import render_coast_sheet
from render_world_rivers import render_river_sheet
from render_world_patterns import render_pattern_sheet
from render_world_landforms import render_interior_sheet, render_landform_sheet

LAYOUTS = {"Earthlike": "类地", "Pangea": "盘古大陆", "Archipelago": "群岛", "ManyContinents": "多大陆"}
LEGEND = {
    "海洋": "#183550", "外流区": "#91c9a5", "内流区": "#e3bc78",
    "多雨内流区": "#d96a4e", "大河": "#257bb3", "湖泊": "#8adeff",
}
INK = "#12334a"
SUB = "#486578"


def read_samples(folder):
    samples = {}
    with (folder / "quality.csv").open(encoding="utf-8-sig", newline="") as source:
        for row in csv.DictReader(source):
            key = row.pop("layout"), int(row.pop("seed"))
            metrics = {name: float(value) for name, value in row.items()}
            if key in samples or key[0] not in LAYOUTS or not all(map(math.isfinite, metrics.values())):
                raise ValueError(f"Invalid sample {key}")
            samples[key] = metrics
    if any(sum(key[0] == layout for key in samples) != 5 for layout in LAYOUTS):
        raise ValueError("Expected five seeds for each of the four layouts")
    return samples


def review(layout, row, previous):
    # Inspection prompts only. A different layout can legitimately need different targets.
    if layout == "Archipelago" and row["largestLandPct"] > 50:
        yield "单个岛屿占陆地过半"
    if layout == "Pangea" and row["largestLandPct"] < 80:
        yield "超级大陆分裂"
    if layout == "ManyContinents" and row["majorLandmasses"] < 4:
        yield "百万平方公里以上的陆块少于四块"
    if layout == "Earthlike" and not 15 <= row["highPct"] <= 30:
        yield "类地高地占比超出初筛范围"
    if row["seaDrainPct"] < 50:
        yield "内流区超过陆地一半"
    if row.get("largeClosedPct", 0) > 100 / 3:
        yield "大型内流区超过陆地三分之一"
    if row["wetClosedPct"] > 10:
        yield "多雨内流区超过陆地一成"
    if row["mainOceanPct"] < 95:
        yield "海洋连通性偏低"
    if row["seconds"] > 10:
        yield "生成超过十秒"
    if previous:
        for name, label in [("suitablePct", "宜居区"), ("forestPct", "热带森林"), ("desertPct", "沙漠")]:
            if abs(previous[name] - row[name]) > 5:
                yield f"{label}占比变化超过五个百分点"
        if row["allocatedMiB"] > previous["allocatedMiB"] * 1.1:
            yield "托管分配量增长超过一成"
        if row["suitableRegionKm2"] < previous["suitableRegionKm2"] * 0.5:
            yield "最大连片宜居区缩小超过一半"
        if row["riverKm"] < previous["riverKm"] * 0.5:
            yield "最长连续入海河段缩短超过一半"


@lru_cache
def font(size, bold):
    return ImageFont.truetype("msyhbd.ttc" if bold else "msyh.ttc", size)


ELEVATION = {
    0: "#183550", 1: "#75af94", 15: "#bad7a0", 30: "#e4dfac",
    60: "#dba564", 100: "#a56444", 150: "#795751", 200: "#d7c8bc", 255: "#ffffff",
}


@lru_cache
def relief_palette():
    colors = []
    for start, end in zip(ELEVATION, list(ELEVATION)[1:]):
        low, high = ImageColor.getrgb(ELEVATION[start]), ImageColor.getrgb(ELEVATION[end])
        for value in range(start, end):
            colors.extend(round(a + (b - a) * (value - start) / (end - start)) for a, b in zip(low, high))
    return colors + [255, 255, 255]


def relief_map(path):
    # Signed metres relative to sea level. Each colour step above water spans 30 m.
    heights = struct.unpack("<460800h", path.read_bytes())
    levels = bytes(0 if h <= 0 else min(255, max(1, (h + 15) // 30)) for h in heights)
    field = Image.frombytes("L", (960, 480), levels)
    colors = field.copy()
    colors.putpalette(relief_palette())
    # Wrap longitude before the slope filter so the date line is not a ridge.
    padded = Image.new("L", (962, 482))
    padded.paste(field, (1, 1))
    padded.paste(field.crop((959, 0, 960, 480)), (0, 1))
    padded.paste(field.crop((0, 0, 1, 480)), (961, 1))
    padded.paste(padded.crop((0, 1, 962, 2)), (0, 0))
    padded.paste(padded.crop((0, 480, 962, 481)), (0, 481))
    shade = padded.filter(ImageFilter.Kernel((3, 3), (-2, -1, 0, -1, 0, 1, 0, 1, 2), scale=2, offset=128))
    shade = shade.crop((1, 1, 961, 481))
    shade = shade.point(lambda x: min(174, max(72, x)))
    result = ImageChops.add(colors.convert("RGB"), shade.convert("RGB"), offset=-128)
    result.paste(ELEVATION[0], mask=field.point(lambda h: 255 if h == 0 else 0))
    return result


def render_sheet(output, layout, keys, runs, relief=False):
    width, height = 960, 480
    gap, row_height = 36, 556
    sheet = Image.new("RGB", ((width + gap) * len(runs) + gap, 260 + row_height * len(keys)), "#f6f5ef")
    draw = ImageDraw.Draw(sheet)

    def text(x, y, content, size=21, bold=False, color=INK):
        draw.text((x, y), content, font=font(size, bold), fill=color, anchor="lm")

    title = "海岸与山系" if relief else "陆块与流域"
    text(gap, 52, f"{LAYOUTS[layout]}   /   {title}", 36, True)
    text(gap, 106, "等经纬投影     ·     H3  res4     ·     每幅 288,122 格     ·     面积按球面格加权", 21, color=SUB)
    legend = ({"海洋": ELEVATION[0], "低地": ELEVATION[1], "450 m": ELEVATION[15],
               "900 m": ELEVATION[30], "1,800 m": ELEVATION[60], "3,000 m": ELEVATION[100]}
              if relief else LEGEND)
    for index, (name, color) in enumerate(legend.items()):
        x = gap + index * 155
        draw.rounded_rectangle((x, 140, x + 22, 162), 4, fill=color)
        text(x + 30, 150, name, 19)
    palette = [channel for color in LEGEND.values() for channel in ImageColor.getrgb(color)]
    for col, (label, folder, rows) in enumerate(runs):
        x = gap + col * (gap + width)
        if relief:
            mid = median(rows[k]["regionalCoastKm"] for k in keys)
            summary = f"区域海岸长度中位数  {mid / 10000:.2f} 万 km"
        elif layout == "Archipelago":
            mid = median(rows[k]["suitableRegionKm2"] for k in keys)
            summary = f"最大连片宜居区中位数  {mid / 10000:.1f} 万 km²"
        else:
            mid = median(rows[k]["seaDrainPct"] for k in keys)
            summary = f"外流区占比中位数  {mid:.2f}%"
        text(x, 212, f"{label}     {summary}", 27, True)
        for index, key in enumerate(keys):
            y = 247 + index * row_height
            if relief:
                raster = relief_map(folder / f"{layout}-{key[1]}.i16")
            else:
                values = (folder / f"{layout}-{key[1]}.bin").read_bytes()
                if len(values) != width * height or max(values) >= len(LEGEND):
                    raise ValueError(f"Invalid map data {key}")
                raster = Image.frombytes("P", (width, height), values)
                raster.putpalette(palette)
            sheet.paste(raster, (x, y))
            row = rows[key]
            text(x, y + height + 28, f"种子 {key[1]}", 21, True)
            if relief:
                caption = (f"陆地 {row['landPct']:.2f}%     区域海岸 {row['regionalCoastKm'] / 10000:.2f} 万 km     "
                           f"连片高脊 {row['connectedCrestKm2'] / 10000:.1f} 万 km²")
            elif layout == "Archipelago":
                caption = (f"陆地 {row['landPct']:.2f}%     最大岛屿 {row['largestLandPct']:.2f}%     "
                           f"最大连片宜居区 {row['suitableRegionKm2'] / 10000:.1f} 万 km²")
            else:
                caption = f"外流区 {row['seaDrainPct']:.2f}%     "
                if "highlandSeaDrainPct" in row:
                    caption += f"高地外流 {row['highlandSeaDrainPct']:.2f}%     "
                caption += f"最大入海流域 {row['seaBasinKm2'] / 10000:.1f} 万 km²"
            text(x + 180, y + height + 28, caption, 21, color=SUB)
    suffix = "-relief" if relief else ""
    if relief:
        sheet = sheet.quantize(colors=256, dither=Image.Dither.NONE)
    sheet.save(output / f"{layout}{suffix}.png", optimize=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("current", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--before", type=Path)
    args = parser.parse_args()
    current = read_samples(args.current)
    runs = []
    baseline = {}
    if args.before:
        baseline = read_samples(args.before)
        if baseline.keys() != current.keys():
            raise ValueError("Layout and seed pairs must match")
        runs.append(("调整前", args.before, baseline))
    runs.append(("调整后" if baseline else "当前样本", args.current, current))
    args.output.mkdir(parents=True, exist_ok=True)
    with (args.output / "medians.csv").open("w", encoding="utf-8-sig", newline="") as out:
        writer = csv.writer(out)
        fields = list(next(iter(current.values())))
        writer.writerow(["layout", "run", *fields])
        for layout in LAYOUTS:
            for label, _, rows in runs:
                group = [row for key, row in rows.items() if key[0] == layout]
                # Older baselines do not contain the highland and closed-basin metrics.
                writer.writerow([layout, label, *(median(r[name] for r in group) if name in group[0] else ""
                                                 for name in fields)])
    with (args.output / "review.csv").open("w", encoding="utf-8-sig", newline="") as out:
        writer = csv.writer(out)
        writer.writerow(["layout", "seed", "review"])
        for key, row in current.items():
            warnings = list(review(key[0], row, baseline.get(key)))
            writer.writerow([*key, "、".join(warnings)])
            if warnings:
                print(*key, *warnings)
    for layout in LAYOUTS:
        keys = [k for k in current if k[0] == layout]
        render_sheet(args.output, layout, keys, runs)
        if all("regionalCoastKm" in rows[keys[0]] for _, _, rows in runs):
            render_sheet(args.output, layout, keys, runs, relief=True)
        if all("slopePairs" in rows[keys[0]] for _, _, rows in runs):
            render_climate_sheet(args.output, keys, runs, LAYOUTS[layout], font)
        if all("seaMouths" in rows[keys[0]] for _, _, rows in runs):
            render_river_sheet(args.output, keys, runs, LAYOUTS[layout], font)
        if all("joinCount" in rows[keys[0]] for _, _, rows in runs):
            render_pattern_sheet(args.output, keys, runs, LAYOUTS[layout], font, relief_map)
        if all("mouthPlainKm2" in rows[keys[0]] for _, _, rows in runs):
            render_landform_sheet(args.output, keys, runs, LAYOUTS[layout], font, relief_map)
        if all("wetValleyKm2" in rows[keys[0]] for _, _, rows in runs):
            render_interior_sheet(args.output, keys, runs, LAYOUTS[layout], font, relief_map)
        if all("narrowLandKm2" in rows[keys[0]] for _, _, rows in runs):
            render_coast_sheet(args.output, keys, runs, LAYOUTS[layout], font)


if __name__ == "__main__":
    main()
