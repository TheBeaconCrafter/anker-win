"""Builds the .ico files from assets/icon.svg and the tray drawing below.

    pip install pillow resvg-py
    python tools/icons/build.py
"""
import io
import pathlib

import resvg_py
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "src/AnkerWin/Assets"
APP_SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
TRAY_SIZES = [16, 20, 24, 28, 32, 40, 48, 64]


def app_svg(size):
    svg = (ROOT / "assets/icon.svg").read_text()
    return svg.replace("<svg ", f'<svg width="{size}" height="{size}" ', 1)


def tray_svg(size, color):
    """Keep the arch light and the inward tilt visible at taskbar scale."""
    band = 1.25 if size == 16 else 1.4
    return f"""<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}"
        viewBox="0 0 16 16" fill="{color}">
      <path d="M1.9 10C.4 5 3.6 {1 + band / 2} 8 {1 + band / 2}
               S15.6 5 14.1 10" fill="none" stroke="{color}" stroke-width="{band}"/>
      <path id="cup" transform="translate(4 11) rotate(-21)"
        d="M.6-3.35Q1.8-3.35 1.8-2V2Q1.8 3.35 .6 3.35C-1.7 3.35-2.6 2-2.6 0S-1.7-3.35 .6-3.35Z"/>
      <use href="#cup" transform="translate(16) scale(-1 1)"/>
    </svg>"""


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
