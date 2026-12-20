#!/usr/bin/env python3
"""Generate a standard macOS AppIcon.icns for GARbro.app using only Python stdlib."""
import math
import os
import struct
import sys
import zlib


def make_png(size: int, dpi: int = 72) -> bytes:
    w = h = size
    rows = bytearray()
    cx, cy = w * 0.5, h * 0.5
    rad = w * 0.42
    corner = w * 0.22

    for y in range(h):
        rows.append(0)
        for x in range(w):
            # Rounded squircle icon mask
            dx = max(abs(x - cx) - (rad - corner), 0.0)
            dy = max(abs(y - cy) - (rad - corner), 0.0)
            dist = math.hypot(dx, dy) - corner
            alpha = max(0.0, min(1.0, 0.5 - dist))
            if alpha <= 0.0:
                rows.extend((0, 0, 0, 0))
                continue

            # Rich indigo-to-teal macOS gradient
            t = (x * 0.35 + y * 0.65) / w
            r = int(28 + (42 - 28) * t)
            g = int(42 + (135 - 42) * t)
            b = int(98 + (168 - 98) * t)

            # Subtle inner highlight border
            if -w * 0.025 < dist < 0:
                r = min(255, r + 35)
                g = min(255, g + 35)
                b = min(255, b + 35)

            # Archive crate + sparkling media chevron glyph in center
            nx = (x - cx) / (w * 0.30)
            ny = (y - cy) / (w * 0.30)

            in_box = (-0.72 <= nx <= 0.72 and -0.40 <= ny <= 0.68)
            in_lid = (-0.82 <= nx <= 0.82 and -0.68 <= ny <= -0.34)
            in_slot = (-0.24 <= nx <= 0.24 and -0.14 <= ny <= 0.04)
            in_chevron = (0.14 <= ny <= 0.52 and abs(nx) <= (0.52 - ny) * 0.65)

            if in_lid:
                r, g, b = 244, 248, 255
            elif in_box:
                if in_slot:
                    r, g, b = 36, 72, 128
                elif in_chevron:
                    r, g, b = 96, 224, 210
                else:
                    r, g, b = 224, 236, 252

            rows.extend((r, g, b, int(alpha * 255)))

    def chunk(ctype: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + ctype + data + struct.pack(">I", zlib.crc32(ctype + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)
    srgb = b"\x00"  # Perceptual rendering intent
    ppm = int(round(dpi / 0.0254))
    phys = struct.pack(">IIB", ppm, ppm, 1)
    return (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", ihdr)
        + chunk(b"sRGB", srgb)
        + chunk(b"pHYs", phys)
        + chunk(b"IDAT", zlib.compress(bytes(rows), 9))
        + chunk(b"IEND", b"")
    )


def build_icns() -> bytes:
    # Standard macOS PNG-backed ICNS icon types (1x and Retina 2x)
    entries = [
        (b"icp4", 16, 72),    # 16x16
        (b"ic11", 32, 144),   # 16x16@2x
        (b"icp5", 32, 72),    # 32x32
        (b"ic12", 64, 144),   # 32x32@2x
        (b"icp6", 64, 72),    # 64x64
        (b"ic07", 128, 72),   # 128x128
        (b"ic13", 256, 144),  # 128x128@2x
        (b"ic08", 256, 72),   # 256x256
        (b"ic14", 512, 144),  # 256x256@2x
        (b"ic09", 512, 72),   # 512x512
        (b"ic10", 1024, 144), # 512x512@2x
    ]
    body = bytearray()
    cache = {}
    for ostype, size, dpi in entries:
        key = (size, dpi)
        if key not in cache:
            cache[key] = make_png(size, dpi)
        payload = cache[key]
        body.extend(ostype)
        body.extend(struct.pack(">I", 8 + len(payload)))
        body.extend(payload)
    return b"icns" + struct.pack(">I", 8 + len(body)) + bytes(body)


def main():
    if len(sys.argv) != 2:
        print("Usage: make-icns.py <output.icns>", file=sys.stderr)
        sys.exit(2)
    out_icns = os.path.abspath(sys.argv[1])
    os.makedirs(os.path.dirname(out_icns), exist_ok=True)
    with open(out_icns, "wb") as f:
        f.write(build_icns())


if __name__ == "__main__":
    main()
