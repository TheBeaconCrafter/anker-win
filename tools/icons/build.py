"""Builds the .ico files from assets/icon.svg and the tray drawing below.

    pip install pillow resvg-py
    python tools/icons/build.py
"""
import io
import pathlib
import re

import resvg_py
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "src/AnkerWin/Assets"
APP_SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
TRAY_SIZES = [16, 20, 24, 28, 32, 40, 48, 64]
# Below this size the equalizer bars turn to mush, so they are left out.
SMALLEST_WITH_BARS = 32


def app_svg(size):
    svg = (ROOT / "assets/icon.svg").read_text()
    if size < SMALLEST_WITH_BARS:
        svg = re.sub(r'<g id="bars".*?</g>', "", svg, flags=re.S)
        svg = svg.replace('stroke-width="16"', 'stroke-width="20"')
    return svg.replace("<svg ", f'<svg width="{size}" height="{size}" ', 1)


def tray_svg(size, color):
    """Drawn for each size with edges on whole pixels, so it stays sharp in the taskbar."""
    unit = size / 16
    left = round(unit)
    top = round(unit)
    bottom = size - round(1.5 * unit)
    band = round(1.5 * unit * 2) / 2
    cup_width = round(3.25 * unit)
    cup_top = round(8 * unit)
    right = size - left
    inset = round(0.75 * unit) + band / 2
    radius = (right - left) / 2 - inset
    middle = top + band / 2 + radius
    cup = f'y="{cup_top}" width="{cup_width}" height="{bottom - cup_top}" rx="{1.25 * unit}"'
    return f"""<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}">
      <path d="M{left + inset} {cup_top + unit}V{middle}a{radius} {radius} 0 0 1 {2 * radius} 0V{cup_top + unit}"
        fill="none" stroke="{color}" stroke-width="{band}"/>
      <g fill="{color}"><rect x="{left}" {cup}/><rect x="{right - cup_width}" {cup}/></g></svg>"""


def render(svg):
    return Image.open(io.BytesIO(bytes(resvg_py.svg_to_bytes(svg_string=svg)))).convert("RGBA")


def save(name, images):
    largest = images[-1]
    largest.save(OUTPUT / name, sizes=[i.size for i in images], append_images=images[:-1])


def main():
    save("app.ico", [render(app_svg(s)) for s in APP_SIZES])
    save("tray-dark.ico", [render(tray_svg(s, "#fff")) for s in TRAY_SIZES])
    save("tray-light.ico", [render(tray_svg(s, "#000")) for s in TRAY_SIZES])


if __name__ == "__main__":
    main()
