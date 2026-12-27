#!/usr/bin/env python3
"""Draws Shellhouse's icon, a house with a prompt in it on a rounded square, and writes it in the sizes each platform wants.

Run from the repository root:  python build/make-icons.py
It needs nothing beyond Python itself. The same shape is drawn at runtime by src/Elio.Desktop/AppIcon.cs,
and docs/icon.svg is the same again, so change all three together.
"""
import os
import struct
import zlib

BACKGROUND = (0x0F, 0x6B, 0x5C)
HOUSE = (0xFF, 0xF4, 0xDC)
PROMPT = (0xFF, 0xC2, 0x47)
SAMPLES = 4  # each pixel is the average of this many points a side, which smooths the edges

# The mark on a 64 by 64 grid, as strokes with round ends: where each starts and ends, half its width, its color.
STROKES = (
    ((12, 31), (32, 13), 2.75, HOUSE), ((32, 13), (52, 31), 2.75, HOUSE),  # the roof
    ((17, 32), (17, 50), 2.75, HOUSE), ((17, 50), (47, 50), 2.75, HOUSE), ((47, 50), (47, 32), 2.75, HOUSE),  # the walls
    ((26, 31), (32, 36.5), 2.25, PROMPT), ((32, 36.5), (26, 42), 2.25, PROMPT),  # the ">"
    ((35, 42), (39, 42), 2.25, PROMPT),  # the "_"
)


def near(x, y, start, end, reach):
    """Whether a point is within reach of the line from start to end."""
    (ax, ay), (bx, by) = start, end
    dx, dy = bx - ax, by - ay
    along = max(0.0, min(1.0, ((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy)))
    return (x - ax - along * dx) ** 2 + (y - ay - along * dy) ** 2 <= reach * reach


def covered(x, y, corner):
    """What is at a point of the 64 by 64 design: None outside the square, else the color there."""
    cx = min(max(x, corner), 64 - corner)
    cy = min(max(y, corner), 64 - corner)
    if (x - cx) ** 2 + (y - cy) ** 2 > corner ** 2:
        return None

    return next((color for start, end, reach, color in STROKES if near(x, y, start, end, reach)), BACKGROUND)


def draw(size, corner):
    """The icon as rows of RGBA bytes."""
    rows = []
    for py in range(size):
        row = bytearray()
        for px in range(size):
            red = green = blue = alpha = 0
            for sy in range(SAMPLES):
                for sx in range(SAMPLES):
                    color = covered((px + (sx + 0.5) / SAMPLES) * 64 / size, (py + (sy + 0.5) / SAMPLES) * 64 / size, corner)
                    if color is not None:
                        red += color[0]
                        green += color[1]
                        blue += color[2]
                        alpha += 1
            total = SAMPLES * SAMPLES
            row += bytes((red // alpha, green // alpha, blue // alpha, alpha * 255 // total)) if alpha else bytes(4)
        rows.append(bytes(row))
    return rows


def png(size, corner=14):
    def chunk(kind, data):
        body = kind + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)

    rows = draw(size, corner)
    if corner == 0:
        # Nothing is see-through in a full square, and the App Store takes no icon with an alpha channel.
        rows = [bytes(value for at, value in enumerate(row) if at % 4 != 3) for row in rows]
    pixels = b"".join(b"\x00" + row for row in rows)
    header = struct.pack(">IIBBBBB", size, size, 8, 2 if corner == 0 else 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(pixels, 9)) + chunk(b"IEND", b"")


def ico(sizes):
    """A Windows icon file holding one PNG per size."""
    images = [png(size) for size in sizes]
    out = struct.pack("<HHH", 0, 1, len(sizes))
    offset = 6 + 16 * len(sizes)
    for size, image in zip(sizes, images):
        out += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(image), offset)
        offset += len(image)
    return out + b"".join(images)


def write(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as file:
        file.write(data)
    print(f"{path}  {len(data)} bytes")


if __name__ == "__main__":
    write("src/Elio.Desktop/shellhouse.ico", ico([16, 24, 32, 48, 64, 256]))
    for density, size in (("mdpi", 48), ("hdpi", 72), ("xhdpi", 96), ("xxhdpi", 144), ("xxxhdpi", 192)):
        write(f"src/Elio.Android/Resources/mipmap-{density}/icon.png", png(size))
    write("build/icon-512.png", png(512))
    write("build/icon-1024.png", png(1024))
    # iOS rounds the corners itself.
    write("src/Elio.iOS/Assets.xcassets/AppIcon.appiconset/icon-1024.png", png(1024, 0))
