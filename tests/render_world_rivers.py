"""Render continuous segments of measured annual flow from --world-quality (Pillow)."""

import struct
from PIL import Image, ImageDraw

SEA = "#c7dae3"
LAND = "#f1e8d5"
LAKE = "#29aab7"
MOUTH = "#bc542f"
# Lower flow threshold in m³/s, colour and line width at twice the overview resolution.
CHANNELS = [(200, "#81adbd", 1), (1000, "#2879a2", 2), (5000, "#144267", 4)]


def river_map(folder, key, scale=2, minimum=200, mouth_threshold=2000):
    name = f"{key[0]}-{key[1]}"
    width, height = 960 * scale, 480 * scale
    surface = Image.frombytes("L", (960, 480), (folder / f"{name}.bin").read_bytes())
    image = Image.new("RGB", surface.size, LAND)
    image.paste(SEA, mask=surface.point(lambda x: 255 if x == 0 else 0))
    image.paste(LAKE, mask=surface.point(lambda x: 255 if x == 5 else 0))
    image = image.resize((width, height), Image.Resampling.NEAREST)
    draw = ImageDraw.Draw(image)
    mouths = []
    reaches = [[] for _ in CHANNELS]
    data = (folder / f"{name}.rivers").read_bytes()
    for lon, lat, end_lon, end_lat, flow, ocean in struct.iter_unpack("<fffff?", data):
        if flow < minimum:
            continue
        x, y = (lon + 180) * width / 360, (90 - lat) * height / 180
        dx = ((end_lon - lon + 180) % 360 - 180) * width / 360
        end_y = (90 - end_lat) * height / 180
        group = 2 if flow >= CHANNELS[2][0] else 1 if flow >= CHANNELS[1][0] else 0
        reaches[group].append((x, y, x + dx, end_y))
        if ocean and flow >= mouth_threshold:
            mouths.append((x, y))
    for segments, (_, color, stroke) in zip(reaches, CHANNELS):
        for x, y, end_x, end_y in segments:
            draw.line((x, y, end_x, end_y), color, stroke)
            if end_x < 0 or end_x >= width:
                offset = width if end_x < 0 else -width
                draw.line((x + offset, y, end_x + offset, end_y), color, stroke)
    for x, y in mouths:
        draw.ellipse((x - 3, y - 3, x + 3, y + 3), fill=MOUTH, outline="#fff9ec")
    return image


def render_river_sheet(output, keys, runs, layout_name, font):
    sheet = Image.new("RGB", (32 + 992 * len(runs), 3040), "#f8f7f2")
    draw = ImageDraw.Draw(sheet)

    def label(x, y, text, size=20, bold=False, color="#153a52"):
        draw.text((x, y), text, fill=color, font=font(size, bold), anchor="lm")

    label(32, 45, f"{layout_name}   /   河网与湖泊", 34, True)
    label(465, 48, "球面格网 res4    ·    年均流量（m³/s）", 22)
    legend = [(f"≥ {limit:,}", color) for limit, color, _ in CHANNELS]
    legend.extend([("年末湖面", LAKE), ("入海口 ≥ 2,000", MOUTH)])
    for n, (title, color) in enumerate(legend):
        x = 32 + n * 182
        draw.rounded_rectangle((x, 92, x + 19, 111), 4, fill=color)
        label(x + 28, 101, title)
    label(32, 156, "图中只显示较大河流。统计包含年均流量达到 10 m³/s 的河段，短河入海前连续河长不足 150 km。", 19)
    for col, (stage, folder, rows) in enumerate(runs):
        x = 32 + col * 992
        for n, key in enumerate(keys):
            y = 212 + n * 565
            row = rows[key]
            label(x, y, f"{stage}   /   种子 {key[1]}", 23, True)
            label(x + 325, y, f"最长入海河段   {row['riverKm']:,.0f} km     前五条均长   {row['topFiveKm']:,.0f} km", 21)
            raster = river_map(folder, key).resize((960, 480), Image.Resampling.LANCZOS)
            sheet.paste(raster, (x, y + 26))
            description = (f"短河入海口   {row['shortMouths']:,.0f}      长支流交汇点   {row['majorJunctions']:,.0f}"
                           f"      跨格湖泊 / 全部湖泊   {row['multiCellLakes']:.0f} / {row['lakes']:.0f}")
            label(x, y + 530, description, 20, color="#425e70")
    sheet.quantize(colors=256, dither=Image.Dither.NONE).save(output / f"{keys[0][0]}-rivers.png", optimize=True)
