"""Render the fixed-area fragmentation experiment from its diagnostic CSV outputs."""

import csv
import json
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


OUTPUT = Path(__file__).resolve().parent / "World.Tests.Local" / "bin" / "controlled-monsoon"


def font(size):
    return ImageFont.truetype("C:/Windows/Fonts/arial.ttf", size)


def ramp(value, maximum):
    stops = [(38, 69, 132), (35, 151, 174), (246, 208, 67)]
    position = max(0.0, min(1.0, value / maximum)) * 2
    index = min(1, int(position))
    fraction = position - index
    return tuple(round(stops[index][channel] * (1 - fraction) + stops[index + 1][channel] * fraction)
                 for channel in range(3))


def main():
    report = json.loads((OUTPUT / "report.json").read_text(encoding="utf-8"))
    results = [row for row in report["Results"] if row["StepDegrees"] == 1]
    image = Image.new("RGB", (1540, 1090), "white")
    draw = ImageDraw.Draw(image)
    draw.text((35, 20), "Fixed-area, fixed-latitude fragmentation experiment", fill="#17364c", font=font(29))
    draw.text((35, 64), "Same land area in every latitude row | land +100 m | ocean -1000 m | unchanged default climate equations",
              fill="#445e70", font=font(19))
    columns = [("Land layout", None, 1), ("Monthly temperature range", "temperature_range_c", 35),
               ("Thermal pressure range", "thermal_pressure_range_hpa", 20),
               ("Thermal effect on seasonal wind", "wind", 0.6)]
    for column, (title, key, maximum) in enumerate(columns):
        x = 35 + column * 380
        draw.text((x, 109), title, fill="#17364c", font=font(19))
        if key:
            for pixel in range(160):
                draw.line((x + pixel, 141, x + pixel, 151), fill=ramp(pixel / 159 * maximum, maximum))
            units = "C" if "temperature" in key else "hPa" if "pressure" in key else "proxy"
            draw.text((x + 171, 136), f"0 - {maximum:g} {units}", fill="#445e70", font=font(15))

    for index, result in enumerate(results):
        y = 236 + index * 264
        draw.text((35, y - 52), f'{result["Name"]}: {result["Landmasses"]} separate landmasses', fill="#17364c", font=font(21))
        fields = list(csv.DictReader(open(result["FieldsCsv"], encoding="utf-8", newline="")))
        coasts = list(csv.DictReader(open(result["CoastCsv"], encoding="utf-8", newline="")))
        for column, (_, key, maximum) in enumerate(columns):
            x, width, height = 35 + column * 380, 351, 181
            draw.rectangle((x, y, x + width, y + height), fill="#edf4f8", outline="#94acbc")
            for row in fields:
                latitude = float(row["latitude"])
                if abs(latitude) > 55:
                    continue
                if row["land"].lower() != "true":
                    continue
                # Rotate the longitude origin by 180 degrees for display so the
                # single continent is visibly connected rather than split by the map seam.
                longitude = (float(row["longitude"]) + 360) % 360 - 180
                px = x + (longitude + 180) / 360 * width
                py = y + (55 - latitude) / 110 * height
                color = "#456477" if key is None else "#b5c4ce" if key == "wind" else ramp(float(row[key]), maximum)
                draw.rectangle((px - 0.49, py - height / 220, px + width / 360, py + height / 220), fill=color)
            if key == "wind":
                for row in coasts:
                    if row["kind"] != "Surface":
                        continue
                    longitude = (float(row["longitude"]) + 360) % 360 - 180
                    px = x + (longitude + 180) / 360 * width
                    py = y + (55 - float(row["latitude"])) / 110 * height
                    value = float(row["thermal_effect_on_total_seasonal_vector_change"])
                    draw.ellipse((px - 1, py - 1, px + 1, py + 1), fill=ramp(value, maximum))
            for latitude in [-50, 0, 50]:
                py = y + (55 - latitude) / 110 * height
                draw.line((x, py, x + width, py), fill="#cbd8e2")
        draw.text((35, y + 193), f'Area-weighted land mean: temperature range {result["LandTemperatureRangeC"]:.2f} C; thermal pressure range {result["LandThermalPressureRangeHpa"]:.2f} hPa.',
                  fill="#445e70", font=font(17))
    draw.text((35, 1031), "1-degree regular spherical grid; paired coasts compare equal latitude/orientation weights. Wind strength is a 0-1 display proxy.",
              fill="#445e70", font=font(17))
    path = OUTPUT / "controlled-comparison.png"
    image.save(path)
    print(path)


if __name__ == "__main__":
    main()
