"""Render climate regions from the res4 world quality audit (Pillow)."""

from PIL import Image, ImageColor, ImageDraw

SEA = "#cbdce6"
LAKE = "#449ab3"
RAIN = list(enumerate(["#ba7139", "#e1a955", "#e4da84", "#8cbd77", "#33a591", "#237cb2", "#28397b"]))
RAIN_LABELS = ["极少", "稀少", "偏少", "适中", "充沛", "丰沛", "极多"]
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


# Stable BiomeType IDs from the binary map. Plotting groups may change independently.
BIOME_NAMES = {
    2: "IceCap", 3: "Tundra", 14: "TropicalRainforest", 15: "TropicalMonsoon",
    16: "TropicalSavanna", 17: "HotDesert", 18: "ColdDesertKoppen", 19: "HotSteppe",
    20: "ColdSteppe", 21: "HumidSubtropical", 22: "Oceanic", 23: "MonsoonSubtropical",
    24: "MediterraneanHot", 25: "MediterraneanCool", 26: "ContinentalHot",
    27: "ContinentalWarm", 28: "Subarctic", 29: "ContinentalDry",
}


def indexed_map(data, colors):
    raster = Image.frombytes("P", (960, 480), data)
    raster.putpalette([v for color in colors for v in ImageColor.getrgb(color)])
    return raster.convert("RGB")


def climate_maps(path):
    data = path.read_bytes()
    if len(data) != 960 * 480 * 2:
        raise ValueError(f"Invalid climate raster {path}")
    types = data[::2]
    colors = [SEA, LAKE] + [None] * 28
    palette = {name: color for _, color, group in BIOMES for name in group}
    for code, name in BIOME_NAMES.items():
        colors[code] = palette[name]
    if any(k >= len(colors) or not colors[k] for k in set(types)):
        raise ValueError(f"Unknown biome code in {path}")
    zones = indexed_map(types, [c or SEA for c in colors])
    grades = data[1::2]
    if max(grades) >= len(RAIN):
        raise ValueError(f"Unknown rain grade in {path}")
    bins = bytes(k if k < 2 else 2 + grade for k, grade in zip(types, grades))
    rain = indexed_map(bins, [SEA, LAKE, *(c for _, c in RAIN)])
    return rain, zones


def render_climate_sheet(output, keys, runs, layout_name, font):
    layout = keys[0][0]
    pitch = 1100
    sheet = Image.new("RGB", (32 + 992 * len(runs), 240 + pitch * len(keys)), "#f6f5ef")
    draw = ImageDraw.Draw(sheet)

    def label(x, y, text, size=20, bold=False, color="#12334a"):
        draw.text((x, y), text, font=font(size, bold), fill=color, anchor="lm")

    def swatch(x, y, title, color):
        draw.rounded_rectangle((x, y - 9, x + 18, y + 9), 3, fill=color, outline="#abbac1")
        label(x + 26, y, title, 18)

    label(32, 43, f"{layout_name}   /   降水与生物群系", 34, True)
    label(520, 45, "同一种子的上图为降水等级，下图为气候分类", 21)
    label(32, 101, "降水等级", 21, True)
    for j, (threshold, color) in enumerate(RAIN):
        swatch(235 + j * 95, 101, RAIN_LABELS[threshold], color)
    for j, (name, color, _) in enumerate(BIOMES):
        swatch(32 + j % 5 * 192, 149 + j // 5 * 39, name, color)
    if len(runs) == 2:
        label(1024, 101, "沿海和内陆均取南北纬 15° 至 40°、海拔低于 900 米的陆地。", 22)
        label(1024, 145, "沿海距岸不超过 250 公里，内陆距岸至少 900 公里。无对应区域时以横线标记。", 21)
        label(1024, 189, "迎风坡较湿的比例按山脊两侧配对的月降水等级计算，括号内为样本对数。", 21)
    for col, (stage, folder, rows) in enumerate(runs):
        x = 32 + col * 992
        for row_index, key in enumerate(keys):
            y = 255 + pitch * row_index
            data = rows[key]
            label(x, y, f"{stage}   /   种子 {key[1]}", 26, True)
            samples = int(data["slopePairs"])
            wet = f"{data['windwardWetterPct']:.1f}%（{samples} 对）" if samples else "—"
            label(x + 350, y, f"迎风坡较湿   {wet}", 21)
            label(x + 735, y, f"平均等级   {data['rainGrade']:.1f}", 21)
            rain, zones = climate_maps(folder / f"{layout}-{key[1]}.climate")
            sheet.paste(rain, (x, y + 30))
            sheet.paste(zones, (x, y + 522))
            coast = f"{data['coastRainGrade']:.1f}" if data["coastAreaKm2"] else "—"
            inland = f"{data['inlandRainGrade']:.1f}" if data["inlandAreaKm2"] else "—"
            caption = (f"沿海 / 内陆降水等级   {coast} / {inland}       沙漠   {data['desertPct']:.1f}%"
                       f"       半干旱草原   {data['steppePct']:.1f}%       热带森林   {data['forestPct']:.1f}%")
            label(x, y + 1034, caption, 21, color="#486578")
    sheet.quantize(colors=256, dither=Image.Dither.NONE).save(output / f"{layout}-climate.png", optimize=True)
