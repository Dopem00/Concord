"""Concord Desktop's icon: src/Concord.Desktop/Concord.ico from Concord's mark (the release art's 512 px mark, the same
file as web/img/concord-mark.png). Sizes 16, 20, 24, 32, 40, 48, 64 (32-bit BMP frames with an AND mask, which every
Windows icon reader takes) and 256 (PNG frame, as Windows Explorer expects). Corners rounded to transparent; the sizes up
to 24 px show only the middle of the mark (the gold C and its ring), since the outer dots are below one pixel there.

usage: python -I tools/desktop_icon.py [mark.png] [out.ico]
"""
import io
import struct
import sys
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
SIZES = [16, 20, 24, 32, 40, 48, 64, 256]


def rounded(im: Image.Image, radius: float) -> Image.Image:
    """im with its corners cut to transparent at radius (a share of the side), drawn at 4x and scaled down (soft edge)."""
    s = im.size[0]
    big = Image.new("L", (s * 4, s * 4), 0)
    ImageDraw.Draw(big).rounded_rectangle([0, 0, s * 4 - 1, s * 4 - 1], radius=radius * s * 4, fill=255)
    out = im.convert("RGBA")
    out.putalpha(big.resize((s, s), Image.Resampling.LANCZOS))
    return out


def frame(mark: Image.Image, size: int) -> Image.Image:
    src = mark.crop((112, 112, 400, 400)) if size <= 24 else mark
    return rounded(src.resize((size, size), Image.Resampling.LANCZOS), 0.18 if size > 24 else 0.22)


def bmp_frame(im: Image.Image) -> bytes:
    """BITMAPINFOHEADER (height doubled for the mask), BGRA rows bottom-up, then the 1-bit AND mask (all 0: alpha decides)."""
    w, h = im.size
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    rgba = im.tobytes()
    rows = bytearray()
    for y in range(h - 1, -1, -1):
        line = rgba[y * w * 4:(y + 1) * w * 4]
        for x in range(0, w * 4, 4):
            rows += bytes((line[x + 2], line[x + 1], line[x], line[x + 3]))
    mask_row = ((w + 31) // 32) * 4
    return header + bytes(rows) + bytes(mask_row * h)


def png_frame(im: Image.Image) -> bytes:
    buf = io.BytesIO()
    im.save(buf, "PNG", optimize=True)
    return buf.getvalue()


def main() -> None:
    src = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "src/Concord.Desktop/web/img/concord-mark.png"
    out = Path(sys.argv[2]) if len(sys.argv) > 2 else ROOT / "src/Concord.Desktop/Concord.ico"
    mark = Image.open(src).convert("RGB")
    frames = [(s, png_frame(f) if s >= 256 else bmp_frame(f)) for s in SIZES for f in [frame(mark, s)]]
    head = struct.pack("<HHH", 0, 1, len(frames))
    offset = 6 + 16 * len(frames)
    entries, data = b"", b""
    for s, body in frames:
        entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(body), offset + len(data))
        data += body
    out.write_bytes(head + entries + data)
    print(f"{out}: {len(frames)} sizes, {out.stat().st_size} bytes")


if __name__ == "__main__":
    main()
