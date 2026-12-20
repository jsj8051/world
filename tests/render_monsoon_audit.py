"""Summarize and render the measured coast CSVs; never runs or changes the climate model."""

import csv
import json
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


OUTPUT = Path(__file__).resolve().parent / "World.Tests.Local" / "bin" / "monsoon"
GRAY = "#b7c2cc"
BLUE = "#2464a5"
ORANGE = "#dc621b"


def load_rows(sample):
    with Path(sample["CoastCsv"]).open(encoding="utf-8-sig", newline="") as source:
        rows = list(csv.DictReader(source))
    for row in rows:
        for name in ["latitude", "longitude", "coast_km", "winter_speed", "summer_speed",
                     "winter_inward", "summer_inward", "thermal_winter_inward", "thermal_summer_inward"]:
            row[name] = float(row[name])
        row["turn_deg"] = float(row["turn_deg"]) if row["turn_deg"] else None
        for name in ["strict", "thermal_required", "background_strict"]:
            row[name] = row[name].lower() == "true"
    return rows


def strict(row, speed=0.05, normal=0.02, angle=120):
    return (row["winter_speed"] >= speed and row["summer_speed"] >= speed
            and row["turn_deg"] is not None and row["turn_deg"] >= angle
            and row["winter_inward"] < -normal and row["summer_inward"] > normal)


def summarize(sample, rows):
    summaries = []
    for kind in ["Surface", "Low"]:
        selected = [row for row in rows if row["kind"] == kind]
        length = sum(row["coast_km"] for row in selected)

        def share(predicate):
            return 100 * sum(row["coast_km"] for row in selected if predicate(row)) / length

        # Stronger thresholds are subsets of the original active-wind sample, so all
        # necessary turn angles are available in the CSV. No lower-threshold inference.
        sensitivity = [
            {"speed": speed, "coast_normal": normal, "angle": angle,
             "strict_percent": share(lambda row: strict(row, speed, normal, angle))}
            for speed, normal, angle in [(0.05, 0.02, 120), (0.1, 0.02, 120),
                                         (0.1, 0.05, 120), (0.05, 0.02, 150)]
        ]
        csv_share = share(lambda row: row["strict"])
        weighted_report = [row for row in sample["Summaries"]
                           if row["Kind"] == kind and row["Group"] in ["N/all", "S/all"]]
        report_share = 100 * sum(row["StrictReversalShare"] * row["CoastKm"]
                                 for row in weighted_report) / sum(row["CoastKm"] for row in weighted_report)
        assert abs(csv_share - report_share) < 0.0001, "CSV and source report coverage differ"
        summaries.append({
            "world": sample["Name"], "seed": sample["Seed"], "kind": kind,
            "coast_km": length, "strict_percent": csv_share,
            "background_strict_percent": share(lambda row: row["background_strict"]),
            "thermal_required_percent": share(lambda row: row["thermal_required"]),
            "thermal_normal_reversal_lost_in_total_percent": share(lambda row:
                row["thermal_winter_inward"] < -0.02 and row["thermal_summer_inward"] > 0.02
                and not (row["winter_inward"] < -0.02 and row["summer_inward"] > 0.02)),
            "threshold_sensitivity": sensitivity,
        })
    return summaries


def font(size):
    return ImageFont.truetype("C:/Windows/Fonts/arial.ttf", size)


def render(samples, rows_by_sample, summaries):
    image = Image.new("RGB", (1440, 1050), "white")
    draw = ImageDraw.Draw(image)
    draw.text((55, 22), "Seasonal coastal wind reversal on production H3 res4 worlds", fill="#172d40", font=font(28))
    draw.text((55, 64), "Gray: other eligible coast   Blue: strict reversal   Orange: strict reversal lost without regional thermal forcing",
              fill="#334e61", font=font(19))
    for column, kind in enumerate(["Surface", "Low"]):
        draw.text((80 + column * 710, 108), "Surface wind" if kind == "Surface" else "Low-level wind",
                  fill="#172d40", font=font(23))
    for index, (sample, rows) in enumerate(zip(samples, rows_by_sample)):
        for column, kind in enumerate(["Surface", "Low"]):
            x, y, width, height = 78 + column * 710, 185 + index * 275, 635, 212
            selected = [row for row in rows if row["kind"] == kind]
            summary = next(row for row in summaries if row["world"] == sample["Name"] and row["kind"] == kind)
            draw.text((x, y - 36), f'{sample["Name"]} / seed {sample["Seed"]}  |  strict {summary["strict_percent"]:.1f}% / thermal-required {summary["thermal_required_percent"]:.1f}%',
                      fill="#172d40", font=font(17))
            draw.rectangle((x, y, x + width, y + height), fill="#f5f9fc", outline="#9aafbf")
            for longitude in [-180, -120, -60, 0, 60, 120, 180]:
                px = x + (longitude + 180) / 360 * width
                draw.line((px, y, px, y + height), fill="#dce5ed")
                draw.text((px - 14, y + height + 5), str(longitude), fill="#536d80", font=font(13))
            for latitude in [-60, -30, 0, 30, 60]:
                py = y + (60 - latitude) / 120 * height
                draw.line((x, py, x + width, py), fill="#c8d7e3" if latitude == 0 else "#dce5ed")
                draw.text((x - 35, py - 7), str(latitude), fill="#536d80", font=font(13))
            for priority in [0, 1, 2]:
                for row in selected:
                    value = 2 if row["thermal_required"] else 1 if row["strict"] else 0
                    if value != priority:
                        continue
                    px = x + (row["longitude"] + 180) / 360 * width
                    py = y + (60 - row["latitude"]) / 120 * height
                    radius = [0.65, 1.05, 1.6][value]
                    draw.ellipse((px - radius, py - radius, px + radius, py + radius), fill=[GRAY, BLUE, ORANGE][value])
    draw.text((55, 1010), "5-50 deg coasts only; DJF/JJA vector means; strict: turn >=120 deg, both speeds >=0.05, winter offshore / summer onshore >0.02.",
              fill="#536d80", font=font(16))
    image.save(OUTPUT / "coastal-reversal.png")


def main():
    report = json.loads((OUTPUT / "report.json").read_text(encoding="utf-8"))
    samples = report["Samples"]
    rows = [load_rows(sample) for sample in samples]
    summaries = [summary for sample, data in zip(samples, rows) for summary in summarize(sample, data)]
    (OUTPUT / "coverage-and-sensitivity.json").write_text(json.dumps(summaries, indent=2), encoding="utf-8")
    render(samples, rows, summaries)
    for row in summaries:
        sensitivity = ", ".join(f'{sample["strict_percent"]:.2f}%' for sample in row["threshold_sensitivity"])
        print(f'{row["world"]} {row["kind"]}: strict={row["strict_percent"]:.2f}% thermal-required={row["thermal_required_percent"]:.2f}%'
              f' thermal normal reversal lost in total={row["thermal_normal_reversal_lost_in_total_percent"]:.2f}%'
              f' threshold variants=[{sensitivity}]')
    print(OUTPUT / "coastal-reversal.png")


if __name__ == "__main__":
    main()
