"""Compare landform footprints measured on the final world grid."""

import struct

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageOps

WORLD = (960, 480)
PANEL = (410, 225)
LANDFORMS = (
    ("高原陡缘", "steepRimKm2", 2, 52),
    ("山间盆底", "enclosedFloorKm2", 4, 26),
    ("大河低岸", "lowBankKm2", 8, 42),
    ("河口低平地", "mouthPlainKm2", 16, 26),
)
INTERIORS = (
    ("连片平原", "broadPlainKm2", 1, 120),
    ("过渡丘陵", "hillBeltKm2", 2, 66),
    ("荒漠腹地", "desertCoreKm2", 4, 105),
    ("湿润河谷", "wetValleyKm2", 8, 50),
)


def focus(masks, width, rivers):
    # Prefer areas with the greatest local change in either direction.
    score = masks[0] if len(masks) == 1 else ImageChops.difference(masks[0], masks[-1])
    if not score.getbbox():
        score = masks[0]
    if not score.getbbox():
        return None
    if rivers:
        zone = Image.new("L", WORLD)
        draw = ImageDraw.Draw(zone)
        for x, y, dx, dy, _ in rivers:
            draw.ellipse((x - 3, y - 3, x + 3, y + 3), fill=255)
        wet = ImageChops.multiply(score, zone)
        if wet.getbbox():
            score = wet
    radius = width // 6
    padded = ImageOps.expand(score, (radius, 0))
    padded.paste(score.crop((960 - radius, 0, 960, 480)))
    padded.paste(score.crop((0, 0, radius, 480)), (960 + radius, 0))
    density = padded.filter(ImageFilter.BoxBlur(radius)).crop((radius, 0, 960 + radius, 480))
    density = ImageChops.multiply(density, score)
    y, x = divmod(density.tobytes().index(density.getextrema()[1]), 960)
    height = round(width * PANEL[1] / PANEL[0])
    return (x - width // 2, max(0, min(480 - height, y - height // 2)), width, height)


def crop(field, window):
    left, top, width, height = window
    result = Image.new(field.mode, (width, height))
    for offset in (-960, 0, 960):
        result.paste(field, (offset - left, -top))
    return result


def channels(path):
    for lon, lat, end_lon, end_lat, flow, _ in struct.iter_unpack("<fffff?", path.read_bytes()):
        if flow >= 1000:
            yield ((lon + 180) / 360 * 960, (90 - lat) / 180 * 480,
                   ((end_lon - lon + 180) % 360 - 180) / 360 * 960, (lat - end_lat) / 180 * 480, flow)


def map_panel(relief, mask, window, rivers):
    width, height = PANEL
    if not window:
        return None
    left, top, w, h = window
    result = crop(relief, window).resize(PANEL, Image.Resampling.BILINEAR)
    selected = crop(mask, window).resize(PANEL, Image.Resampling.NEAREST)
    border = ImageChops.subtract(selected, selected.filter(ImageFilter.MinFilter(5)))
    result.paste("#ffdd61", mask=selected)
    result.paste("#af510d", mask=border)
    draw = ImageDraw.Draw(result)
    for x, y, dx, dy, flow in rivers:
        px = ((x - left + 480) % 960 - 480) * width / w
        py = (y - top) * height / h
        if -width <= px <= 2 * width and -height <= py <= 2 * height:
            draw.line((px, py, px + dx * width / w, py + dy * height / h), "#00669e",
                      width=2 if flow < 5000 else 4)
    return result


def render_landform_sheet(output, keys, runs, layout, font, relief_map):
    render_footprints(output, keys, runs, layout, font, relief_map, LANDFORMS,
                      "区域地貌对照", "forms", "landforms", (8, 16))


def render_interior_sheet(output, keys, runs, layout, font, relief_map):
    render_footprints(output, keys, runs, layout, font, relief_map, INTERIORS,
                      "内陆景观对照", "interior", "interiors", (8,))


def render_footprints(output, keys, runs, layout, font, relief_map, columns, title, extension, suffix, river_columns):
    pitch = 46 + 272 * len(runs)
    sheet = Image.new("RGB", (1840, 160 + pitch * len(keys)), "#f8f7f3")
    draw = ImageDraw.Draw(sheet)

    def label(x, y, value, size=20, bold=False, color="#16384d"):
        draw.text((x, y), value, font=font(size, bold), fill=color, anchor="lm")

    label(32, 45, f"{layout}    /    {title}", 34, True)
    label(550, 45, "金色标出符合各列条件的格子，蓝线为大河。上下同位置，数字为全球面积。", 23)
    for column, (heading, _, _, _) in enumerate(columns):
        label(112 + 430 * column, 111, heading, 25, True)
    for index, key in enumerate(keys):
        name = f"{key[0]}-{key[1]}"
        top = 150 + pitch * index
        label(30, top + 4, f"种子  {key[1]}", 20, True)
        fields = []
        for order, (stage, folder, rows) in enumerate(runs):
            fields.append((Image.frombytes("L", WORLD, (folder / f"{name}.{extension}").read_bytes()),
                           relief_map(folder / f"{name}.i16"), list(channels(folder / f"{name}.rivers"))))
            label(24, top + 146 + order * 272, stage, 21, True)
        for column, (_, metric, bit, width) in enumerate(columns):
            masks = [forms.point(lambda value: 255 if value & bit else 0) for forms, _, _ in fields]
            rivers = [reach for _, _, river in fields for reach in river] if bit in river_columns else []
            window = focus(masks, width, rivers)
            for order, (_, _, rows) in enumerate(runs):
                x, y = 112 + 430 * column, top + 32 + 272 * order
                _, relief, rivers = fields[order]
                panel = map_panel(relief, masks[order], window, rivers)
                if panel:
                    sheet.paste(panel, (x, y))
                else:
                    draw.rectangle((x, y, x + PANEL[0], y + PANEL[1]), fill="#e7e8e5")
                    label(x + 108, y + 110, "取样图内未识别到", 21, color="#466378")
                label(x, y + 247, f"{rows[key][metric]:,.0f} km²", 20, color="#466378")
    sheet.quantize(colors=256, dither=Image.Dither.NONE).save(output / f"{keys[0][0]}-{suffix}.png", optimize=True)
