# SPDX-License-Identifier: GPL-2.0-only
"""Self-contained RealLive, CatSystem and NeXAS format regressions."""
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import zlib


def cli(*args, success=True):
    options = [] if args[0] == "convert" else ["--json"]
    result = subprocess.run([*engine, *args, *options], cwd=root, env=env, stdin=subprocess.DEVNULL,
                            capture_output=True, text=True, timeout=30)
    assert result.returncode == (0 if success else 1), (args, result.returncode, result.stdout, result.stderr)
    return json.loads(result.stdout) if options and result.stdout else None


def check_files(name, data, tag, expected):
    path = root / name
    path.write_bytes(data)
    listing = cli("list", path)
    assert listing["format"] == tag and listing["count"] == len(expected), listing
    output = root / (name + "-out")
    result = cli("extract", path, "-o", output)
    assert result["extracted"] == len(expected) and not result["failed"], result
    files = {p.name: p.read_bytes() for p in output.iterdir() if p.is_file()}
    assert files == expected, (name, list(files), list(expected))


def check_voice():
    # 1 is also an FPK signature. Both layouts can describe valid byte ranges.
    for ext, suffix, stride, count in [("OVK", "ogg", 16, 1), ("nwk", "nwa", 12, 1), ("ovk", "ogg", 16, 3)]:
        stem = "voices" + str(count)
        table = bytearray(struct.pack("<I", count))
        body = bytearray()
        expected = {}
        for i in range(count):
            blob = b"OggS" + bytes(range(48 + i))
            off = 4 + count * stride + len(body)
            table += struct.pack("<III", len(blob), off, i + 65).ljust(stride, b"\0")
            body += blob
            expected[f"{stem}#{i + 65:05d}.{suffix}"] = blob
        check_files(stem + "." + ext, table + body, "OVK", expected)
    payload = b"still FPK"
    check_files("other.fpk", struct.pack("<III16s", 1, 28, len(payload), b"a.txt") + payload,
                "FPK", {"a.txt": payload})


def kif(width, offset_adjust=0, last_size=0):
    off = 8 + (width + 8) * 3
    entries = [(b"a.txt", off, 4), (b"empty.txt", off + 4, 0),
               (b"end.txt", off + 4 + offset_adjust, last_size)]
    table = b"".join(struct.pack(f"<{width}sII", *entry) for entry in entries)
    return struct.pack("<4sI", b"KIF\0", len(entries)) + table + b"data"


def check_int():
    for width in (32, 64):
        check_files(f"plain{width}.int", kif(width), "INT",
                    {"a.txt": b"data", "empty.txt": b"", "end.txt": b""})
    path = root / "range.int"
    for bad in (kif(64, offset_adjust=1), kif(64, last_size=1)):
        path.write_bytes(bad)
        cli("list", path, success=False)


def pac(mode, records):
    table = bytearray(struct.pack("<4sII", b"PAC\0", len(records), mode))
    body = bytearray()
    for name, size, encoded in records:
        offset = 12 + 44 * len(records) + len(body)
        table += struct.pack("<32sIII", name.encode(), offset, size, len(encoded))
        body += encoded
    return table + body


def check_pac():
    # A single-segment Zstandard frame containing one final run-length block.
    frame = bytes.fromhex("28 b5 2f fd 20 40 03 02 00 41")
    plain = b"A" * 64
    stored = b"uncompressed"
    for mode, block in [(7, frame), (4, zlib.compress(plain))]:
        records = [("raw.bin", len(stored), stored), ("packed.bin", len(plain), block)]
        check_files(f"mixed{mode}.pac", pac(mode, records), "PAC", {"raw.bin": stored, "packed.bin": plain})
    check_files("old.pac", pac(3, [("text.txt", len(plain), zlib.compress(plain))]), "PAC", {"text.txt": plain})
    for size, encoded in [(64, frame[:-1]), (63, frame), (65, frame)]:
        broken = root / f"incomplete{size}.pac"
        broken.write_bytes(pac(7, [("lost.bin", size, encoded)]))
        output = root / broken.stem
        result = cli("extract", broken, "-o", output, success=False)
        assert result["failed"] == 1 and not (output / "lost.bin").exists(), result


def tile_data():
    return struct.pack("<HH112x", 1, 1) + struct.pack("<5H82x", 0, 0, 0, 1, 1) + b"\x44\x55\x66\xff"


def g00(count, width, height, bad_offset=0, shared=False, final_run=False, short_frame=False):
    tile = tile_data()
    start = 4 + count * 8 + bad_offset
    decoded = struct.pack("<I", count)
    if shared:
        assert count == 2
        decoded += struct.pack("<IiIi", start, len(tile), start, -len(tile))
    else:
        decoded += bytes(8 * (count - 1)) + struct.pack("<II", start, len(tile) - int(short_frame))
    decoded += tile
    packed = b"".join(b"\xff" + decoded[i:i+8] for i in range(0, len(decoded), 8))
    if final_run:
        # Seven literals followed by a 17-byte match with only one byte left in the image.
        packed = packed[:-9] + b"\x7f" + decoded[-8:-1] + b"\x1f\x00"
    header = struct.pack("<BHHI", 2, width, height, count) + bytes(24 * count)
    return header + struct.pack("<II", len(packed) + 8, len(decoded)) + packed


def check_images():
    for name, count, width, height in [("button.G01", 2, 120, 105), ("panel.g01", 1, 280, 36),
                                        ("tiles.g00", 7952, 320, 78), ("many.g01", 40001, 256, 114)]:
        path = root / name
        path.write_bytes(g00(count, width, height))
        info = cli("info", path)
        assert (info["kind"], info["formatTag"], info["width"], info["height"]) == (
            "image", "G00", width, height), info
        if count > 1:
            listing = cli("list", path)
            assert listing["format"] == "G00/v2" and listing["count"] == 1, listing
            entry = listing["entries"][0]
            assert entry["size"] == entry["unpackedSize"] == len(tile_data()), entry
    for suffix in ("g00", "g01"):
        name = "repeat" + suffix
        check_files(name + "." + suffix, g00(2, 120, 105, shared=True), "G00/v2",
                    {name + "#000": tile_data(), name + "#001": tile_data()})
    check_files("tail.g01", g00(2, 213, 156, final_run=True), "G00/v2",
                {"tail#001": tile_data()[:-1] + tile_data()[-2:-1]})
    converted = root / "complete.png"
    cli("convert", root / "button.G01", "-o", converted, "--format", "PNG")
    assert converted.read_bytes().startswith(b"\x89PNG\r\n\x1a\n")
    short = root / "short.g01"
    short.write_bytes(g00(2, 120, 105, short_frame=True))
    output = root / "short.png"
    cli("convert", short, "-o", output, "--format", "PNG", success=False)
    assert not output.exists()
    path = root / "invalid.g00"
    for bad in (g00(2, 320, 78, 1), g00(2, 320, 78, 1, shared=True),
                g00(2, 320, 78)[:-1], struct.pack("<BHHI", 2, 320, 78, 0x7fffffff)):
        path.write_bytes(bad)
        cli("list", path, success=False)


if __name__ == "__main__":
    engine = [str(Path(arg).resolve()) if Path(arg).is_file() else arg for arg in sys.argv[1:]]
    with tempfile.TemporaryDirectory(prefix="garbro-formats-") as directory:
        root = Path(directory).resolve()
        env = dict(os.environ, HOME=str(root), TMPDIR=str(root), DOTNET_CLI_HOME=str(root))
        check_voice()
        check_int()
        check_pac()
        check_images()
        print("  [PASS] OVK/NWK and FPK, INT empty entries, mixed PAC, G00/G01 frames and bounds")
