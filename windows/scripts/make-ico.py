#!/usr/bin/env python3
"""Builds windows/src/EasyScreen/Assets/EasyScreen.ico from docs/icon.png.

Usage: python3 windows/scripts/make-ico.py   (needs Pillow: pip install pillow)
Sizes up to 128 px are stored as 32-bit DIBs (the classic format every tool accepts, including
Inno Setup and the resource compiler); 256 px is stored as PNG, as Windows expects.
"""
import io
import os
import struct

from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SOURCE = os.path.join(ROOT, "docs", "icon.png")
TARGET = os.path.join(ROOT, "windows", "src", "EasyScreen", "Assets", "EasyScreen.ico")
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]


def dib(image):
    """A 32-bit BGRA DIB icon entry: header, bottom-up pixels, then an all-zero AND mask."""
    w, h = image.size
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    pixels = bytearray()
    data = image.tobytes("raw", "BGRA")
    for y in range(h - 1, -1, -1):
        pixels += data[y * w * 4:(y + 1) * w * 4]
    mask_row = ((w + 31) // 32) * 4
    return header + bytes(pixels) + bytes(mask_row * h)


source = Image.open(SOURCE).convert("RGBA")
entries = []
for size in SIZES:
    resized = source.resize((size, size), Image.LANCZOS)
    if size >= 256:
        buffer = io.BytesIO()
        resized.save(buffer, format="PNG", optimize=True)
        entries.append((size, buffer.getvalue()))
    else:
        entries.append((size, dib(resized)))

header = struct.pack("<HHH", 0, 1, len(entries))
offset = len(header) + 16 * len(entries)
directory = b""
for size, data in entries:
    dim = 0 if size >= 256 else size
    directory += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset)
    offset += len(data)

os.makedirs(os.path.dirname(TARGET), exist_ok=True)
with open(TARGET, "wb") as f:
    f.write(header + directory + b"".join(data for _, data in entries))
print(f"wrote {TARGET} ({os.path.getsize(TARGET)} bytes, sizes {SIZES})")
