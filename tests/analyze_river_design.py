"""Offline river hierarchy experiment on the Regional Earthlike 42 res4 audit."""
from array import array
from collections import Counter
import csv
from math import asin, cos, radians, sin, sqrt
from pathlib import Path
import sys
from zipfile import ZipFile


def read_sample(prefix):
    with ZipFile(prefix.with_suffix(".wmap")) as archive:
        def column(key, code):
            values = array(code, archive.read("data/" + key + ".bin"))
            if sys.byteorder != "little" and values.itemsize > 1:
                values.byteswap()
            return values

        ids = column("grid/cell_ids", "Q")
        cells = column("environment/cells", "B")
        downstream = column("hydrology/rivers/downstream", "i")
        river = column("hydrology/rivers/is_river", "B")
        area = column("hydrology/rivers/flow_accum_km2", "d")
        distance = column("query_index/nearest_river_dist_hops", "i")
        count = column("hydrology/rivers/flow_accum", "i")
    positions, discharge = [], []
    with prefix.with_suffix(".csv").open(encoding="utf-8-sig") as source:
        for i, row in enumerate(csv.DictReader(source)):
            if ids[i] != int(row["h3"], 16) or downstream[i] != int(row["downstream"]):
                raise ValueError("Mismatched grid or downstream field")
            positions.append((float(row["lngDeg"]), float(row["latDeg"])))
            discharge.append(float(row["flowM3s"]))
    if len(positions) != len(ids) or len(cells) != 7 * len(ids):
        raise ValueError("Expected one row and seven environment values per cell")
    return positions, downstream, cells[::7], cells[3::7], river, area, discharge, distance, count


def length_km(a, b):
    lon1, lat1 = map(radians, a)
    lon2, lat2 = map(radians, b)
    h = sin((lat2 - lat1) / 2) ** 2 + cos(lat1) * cos(lat2) * sin((lon2 - lon1) / 2) ** 2
    return 12742 * asin(sqrt(min(1, h)))


def longest_inflows(positions, downstream, selected, discharge):
    """Choose which incoming branch continues at each confluence."""
    incoming = Counter(downstream[i] for i in selected)
    ready = [i for i in selected if incoming[i] == 0]
    lead = {}
    length = {}
    for i in ready:
        j = downstream[i]
        length[i] = length.get(lead.get(i), 0) + length_km(positions[i], positions[j])
        if j not in selected:
            continue
        if j not in lead or (length[i], discharge[i], -i) > (length[lead[j]], discharge[lead[j]], -lead[j]):
            lead[j] = i
        incoming[j] -= 1
        if not incoming[j]:
            ready.append(j)
    if len(ready) != len(selected):
        raise ValueError("Cyclic flow")
    return ready, lead, length


def whole_branches(ready, downstream, lead):
    """Identify each branch by its final edge before joining a larger branch."""
    ends = {}
    for i in reversed(ready):
        j = downstream[i]
        ends[i] = ends[j] if lead.get(j) == i else i
    return ends


# From far to near: minimum length in km for sea outlets and other branches, then m³/s.
FIRST_TRIAL = ((650, 650, 600), (200, 200, 60), (0, 0, 0))
STRATEGIC = ((1050, 850, 1000), (550, 400, 300), (360, 240, 100))


def branch_grades(ready, ends, length, downstream, form, discharge, rules):
    levels = {}
    for i in ready:
        if ends[i] != i:
            continue
        j = downstream[i]
        level = next((2 - rank for rank, (coast, inland, flow) in enumerate(rules)
                      if length[i] >= (coast if form[j] == 0 else inland) and discharge[i] >= flow), -1)
        # A qualifying tributary promotes its receiving branch all the way to the outlet.
        levels[i] = max(levels.get(i, -1), level)
        if j in ends:
            parent = ends[j]
            levels[parent] = max(levels.get(parent, -1), levels[i])
    return {i: levels[end] for i, end in ends.items() if levels[end] >= 0}


def compare(prefix):
    pos, nxt, form, rain, river, area, flow, distance, count = read_sample(prefix)
    land = [i for i, kind in enumerate(form) if kind not in (0, 7)]
    current = {i: 2 if flow[i] >= 1000 else 1 if flow[i] >= 100 else 0 for i in land if river[i]}
    incoming = Counter(nxt[i] for i in current)
    heads = [i for i in current if not incoming[i]]
    print("sources, single-cell sources, submerged river cells", len(heads),
          sum(count[i] == 1 for i in heads), sum(form[i] == 7 and river[i] for i in range(len(form))))
    print("rain, land, current, within one hop, pilot")
    candidates = {i for i in current if area[i] >= 6000}
    ready, lead, length = longest_inflows(pos, nxt, candidates, flow)
    ends = whole_branches(ready, nxt, lead)
    trial = branch_grades(ready, ends, length, nxt, form, flow, FIRST_TRIAL)
    strategic = branch_grades(ready, ends, length, nxt, form, flow, STRATEGIC)
    for level in range(7):
        cells = [i for i in land if rain[i] == level]
        print(level, len(cells), sum(i in current for i in cells), sum(0 <= distance[i] <= 1 for i in cells),
              sum(i in trial for i in cells))
    print("model, grade, cells, mouths, single-edge mouths")
    for model, grades in [("current", current), ("trial", trial), ("strategic", strategic)]:
        if model != "current" and any(nxt[i] in candidates and grades.get(nxt[i], -1) < grade
                                      for i, grade in grades.items()):
            raise ValueError("Visible tributary without a downstream channel")
        for level in (2, 1, 0):
            selected = [i for i in grades if grades[i] >= level]
            mouths = [i for i in selected if not form[nxt[i]]]
            targets = {nxt[i] for i in selected}
            print(model, level, len(selected), len(mouths), sum(i not in targets for i in mouths))
    return pos, nxt, flow, current, trial, strategic


def production_comparison(before, after, output):
    """Both folders contain the Regional audit and the matching group/Earthlike-42.bin."""
    columns = []
    for folder in (before, after):
        prefix = folder / "earthlike-42"
        pos, nxt, form, _, river, _, flow, _, _ = read_sample(prefix)
        land = [i for i, kind in enumerate(form) if kind not in (0, 7)]
        if not columns:
            grades = {i: 2 if flow[i] >= 1000 else 1 if flow[i] >= 100 else 0 for i in land if river[i]}
            title = "改造前   /   逐格流量分级"
        else:
            if pos != columns[0][0]:
                raise ValueError("The comparison requires the same grid")
            with prefix.with_suffix(".csv").open(encoding="utf-8-sig") as source:
                grades = {i: int(row["riverGrade"]) for i, row in enumerate(csv.DictReader(source))
                          if int(row["riverGrade"]) >= 0}
            if any(not river[i] or (river[nxt[i]] and grades.get(nxt[i], -1) < g) for i, g in grades.items()):
                raise ValueError("Visible branch leaves the river graph or disappears downstream")
            print("changed downstream", sum(a != b for a, b in zip(columns[0][1], nxt)))
            title = "改造后   /   沿河谷汇流，按整支显示"
        print(folder, "land", len(land), "river", sum(river[i] for i in land))
        captions = []
        for minimum in (2, 1, 0):
            selected = [i for i in grades if grades[i] >= minimum]
            mouths = sum(not form[nxt[i]] for i in selected)
            captions.append(f"全图 {len(selected):,} 河格   ·   非湖陆格的 {len(selected)/len(land):.1%}   ·   {mouths:,} 个入海口")
            print(captions[-1])
        columns.append((pos, nxt, flow, grades, folder / "group/Earthlike-42.bin", title, captions))
    draw_columns(columns, output, "同一片海岸的河网变化", "两次正式生成，按各自岸线与河格中心连线。")


def draw_comparison(sample, coast, output, strategic_view):
    pos, nxt, flow, current, trial, strategic = sample
    titles = ("现有规则   /   逐格流量分级", "离线试验   /   汇水面积起河，整支选取", "战略地图   /   保留主干与主要支流")
    captions = (("大流量河段", "加入中等流量河段", "全部非湖河格"),
                ("沿主干回溯至源区", "加入成片支流", "加入较小汇水区"),
                ("大陆主河", "区域主河与长支流", "补充主要支流，保留河间地"))
    columns = [(pos, nxt, flow, model, coast, titles[i], captions[i])
               for i, model in enumerate((current, trial, strategic))]
    title = "战略地图的河流密度" if strategic_view else "同一片湿润海岸，哪些河流应该出现？"
    draw_columns(columns[1:] if strategic_view else columns[:2], output, title, "固定河床、岸线和年均流量，按格心连线。")


def draw_columns(columns_data, output, title, subtitle):
    """Plot cell-center edges against the matching --world-quality coastline raster."""
    from PIL import Image, ImageDraw, ImageFont

    scale, pixel = 2, 6
    left, top, columns, rows = 524, 204, 120, 76
    width, height = columns * pixel, rows * pixel
    ink, paper, sea, land = "#193448", "#f9f9f6", "#d2e4e9", "#f1e7cd"
    sheet = Image.new("RGB", (1520 * scale, 1700 * scale), paper)
    draw = ImageDraw.Draw(sheet)

    def label(x, y, text, size=22, bold=False):
        font = ImageFont.truetype("msyhbd.ttc" if bold else "msyh.ttc", size * scale)
        draw.text((x * scale, y * scale), text, font=font, anchor="lm", fill=ink)

    def project(i):
        lon, lat = pos[i]
        return ((lon + 180) * 960 / 360 - left) * pixel, ((90 - lat) * 480 / 180 - top) * pixel

    label(30, 42, title, 34, True)
    label(30, 92, "类地 42   /   区域地形   /   H3 res4     ·     " + subtitle, 22)
    for column, (pos, nxt, flow, grades, coast, heading, captions) in enumerate(columns_data):
        raster = coast.read_bytes()
        if len(raster) != 960 * 480:
            raise ValueError("Expected a 960 × 480 drainage map")
        x = 28 + column * 744
        label(x, 151, heading, 26, True)
        for row, minimum in enumerate((2, 1, 0)):
            y = 190 + row * 500
            tile = Image.new("RGB", (width * scale, height * scale), sea)
            pen = ImageDraw.Draw(tile)
            size = pixel * scale
            for v in range(rows):
                for u in range(columns):
                    kind = raster[(v + top) * 960 + u + left]
                    if kind:
                        pen.rectangle((u * size, v * size, (u + 1) * size - 1, (v + 1) * size - 1),
                                      "#52a5b3" if kind == 5 else land)
            for i in sorted(grades, key=flow.__getitem__):
                if grades[i] < minimum:
                    continue
                a, b = project(i), project(nxt[i])
                if abs(a[0] - b[0]) > width:
                    continue
                group = 2 if flow[i] >= 1000 else 1 if flow[i] >= 100 else 0
                pen.line([(round(u * scale), round(v * scale)) for u, v in (a, b)],
                         ("#6a9fab", "#28759a", "#073c63")[group], (2, 4, 7)[group])
            sheet.paste(tile, (x * scale, y * scale))
            label(x, y + 477, ("远景", "中景", "近景")[row], 20, True)
            label(x + 72, y + 477, captions[row], 20)
    sheet.resize((1520, 1700), Image.Resampling.LANCZOS).save(output)


if __name__ == "__main__":
    if len(sys.argv) == 5 and sys.argv[1] == "--production":
        production_comparison(*map(Path, sys.argv[2:]))
        sys.exit(0)
    if len(sys.argv) not in (2, 4, 5) or (len(sys.argv) == 5 and sys.argv[4] != "--strategic"):
        raise SystemExit("Usage: analyze_river_design.py <export prefix> [<drainage.bin> <figure.png> [--strategic]]")
    data = compare(Path(sys.argv[1]))
    if len(sys.argv) >= 4:
        if Path(sys.argv[1]).name != "earthlike-42" or Path(sys.argv[2]).name != "Earthlike-42.bin":
            raise SystemExit("The illustrated window and labels are specific to Earthlike 42")
        draw_comparison(data, Path(sys.argv[2]), Path(sys.argv[3]), len(sys.argv) == 5)
