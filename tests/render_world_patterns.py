"""Local comparisons of sampled river splines, ridge relief and biome patterns."""

from collections import Counter
import math
import struct

from PIL import Image, ImageDraw, ImageFilter

from render_world_climate import climate_maps

SIZE = (526, 240)


def chains(path):
    data = path.read_bytes()
    offset = 0
    while offset < len(data):
        count, flow = struct.unpack_from("<if", data, offset)
        offset += 8
        end = offset + 12 * count
        if count < 2 or end > len(data):
            raise ValueError(f"Invalid channel length in {path}")
        yield flow, list(struct.iter_unpack("<fff", data[offset:end]))
        offset = end


def river_center(curves):
    # Select the busiest neighbourhood on the reference map, independently of the comparison result.
    groups = Counter()
    for flow, pts in curves:
        for p in (pts[0], pts[-1]):
            groups[tuple(round(v * 26) for v in p)] += min(5, math.sqrt(flow / 500))
    if not groups:
        return 1, 0, 0
    group = groups.most_common(1)[0][0]
    points = [p for _, pts in curves for p in (pts[0], pts[-1]) if tuple(round(v * 26) for v in p) == group]
    center = tuple(sum(v) / len(points) for v in zip(*points))
    return tuple(v / math.hypot(*center) for v in center)


def river_panel(curves, center):
    # Local orthographic projection, no breaks at the date line.
    x, y, z = center
    r = math.hypot(x, z) or 1
    east = (-z / r, 0, x / r)
    north = (-y * x / r, r, -y * z / r)
    w, h = SIZE[0] * 2, SIZE[1] * 2
    scale = w * 6371 / 520
    result = Image.new("RGB", (w, h), "#eeeadd")
    draw = ImageDraw.Draw(result)
    for flow, pts in sorted(curves, key=lambda item: item[0]):
        if math.dist(pts[0], center) > 0.06 + 0.012 * len(pts):
            continue
        projected = [(w / 2 + scale * (px * east[0] + pz * east[2]),
                      h / 2 - scale * (px * north[0] + py * north[1] + pz * north[2]))
                     for px, py, pz in pts]
        color = "#103f69" if flow >= 5000 else "#217998" if flow >= 1500 else "#619da6"
        stroke = min(14, round(3 * (flow / 500) ** 0.37))
        draw.line(projected, color, width=stroke, joint="curve")
        for a, b in (projected[0], projected[-1]):
            radius = (stroke - 1) / 2
            draw.ellipse((a - radius, b - radius, a + radius, b + radius), fill=color)
    return result.resize(SIZE, Image.Resampling.LANCZOS)


def window(field, radius, width):
    # Locate a concentration of elevated terrain or dry land within the baseline.
    score = field.filter(ImageFilter.BoxBlur(radius))
    y, x = divmod(score.tobytes().index(score.getextrema()[1]), 960)
    height = round(width * SIZE[1] / SIZE[0])
    left = max(0, min(960 - width, x - width // 2))
    top = max(0, min(480 - height, y - height // 2))
    return left, top, left + width, top + height


def reference_windows(folder, name, curves):
    height = struct.unpack("<460800h", (folder / f"{name}.i16").read_bytes())
    upland = bytes(max(0, min(255, (value - 800) // 8)) for value in height)
    biome = (folder / f"{name}.climate").read_bytes()[::2]
    dry = bytes(240 if 17 <= c <= 20 else 55 if c >= 14 else 0 for c in biome)
    return (river_center(curves), window(Image.frombytes("L", (960, 480), upland), 14, 104),
            window(Image.frombytes("L", (960, 480), dry), 24, 208))


def panels(folder, name, curves, windows, relief_map):
    center, ridge_box, biome_box = windows
    ridge = relief_map(folder / f"{name}.i16").crop(ridge_box)
    _, vegetation = climate_maps(folder / f"{name}.climate")
    return (river_panel(curves, center), ridge.resize(SIZE, Image.Resampling.BILINEAR),
            vegetation.crop(biome_box).resize(SIZE, Image.Resampling.NEAREST))


def render_pattern_sheet(output, keys, runs, layout, font, relief_map):
    pitch = 52 + 291 * len(runs)
    sheet = Image.new("RGB", (1776, 173 + len(keys) * pitch), "#f8f7f3")
    draw = ImageDraw.Draw(sheet)

    def label(x, y, value, size=20, bold=False, color="#13374e"):
        draw.text((x, y), value, font=font(size, bold), fill=color, anchor="lm")

    label(36, 44, f"{layout}    /    地图局部对照", 34, True)
    label(625, 46, "同一种子固定取景。三幅局部图分别取自不同区域，下方数字统计整张地图。", 21)
    for i, title in enumerate(("汇流区的河线采样", "山带的高程与阴影", "低地与干湿过渡")):
        label(112 + 550 * i, 110, title, 24, True)
    for index, key in enumerate(keys):
        name = f"{key[0]}-{key[1]}"
        top = 155 + index * pitch
        label(36, top + 8, f"种子  {key[1]}", 21, True)
        for order, (stage, folder, rows) in enumerate(runs):
            curves = list(chains(folder / f"{name}.curves"))
            if order == 0:
                windows = reference_windows(folder, name, curves)
            y = top + 34 + order * 291
            label(26, y + 120, stage, 21, True)
            data = rows[key]
            p90 = f"{data['joinTurnP90Deg']:.1f}°" if data["joinCount"] else "—"
            captions = (f"主流交汇转角第 90 百分位    {p90}",
                        f"连片高脊总面积    {data['connectedCrestKm2']:,.0f} km²",
                        f"纬度对低地干湿分布的解释比例    {data['dryLatitudePct']:.1f}%")
            for column, panel in enumerate(panels(folder, name, curves, windows, relief_map)):
                x = 112 + 550 * column
                sheet.paste(panel, (x, y))
                label(x, y + 262, captions[column], 19, False, "#466378")
    sheet.quantize(colors=256, dither=Image.Dither.NONE).save(output / f"{keys[0][0]}-patterns.png", optimize=True)
