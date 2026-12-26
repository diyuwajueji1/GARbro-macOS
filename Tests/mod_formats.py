# SPDX-License-Identifier: GPL-2.0-only
"""CLI integration checks for synthetic archive and texture samples."""
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile


def cli(*args):
    result = subprocess.run([*engine, *args], cwd=root, env=env, stdin=subprocess.DEVNULL,
                            capture_output=True, text=True, timeout=30)
    assert result.returncode == 0, (args, result.returncode, result.stdout, result.stderr)
    return result.stdout


def check_archive(path, tag, expected):
    listing = json.loads(cli("list", path, "--json"))
    assert listing["format"] == tag and listing["count"] == len(expected), listing
    sizes = {e["name"].replace("\\", "/"): e["size"] for e in listing["entries"]}
    assert sizes == {name: len(data) for name, data in expected.items()}, sizes

    out = root / tag
    result = json.loads(cli("extract", path, "-o", out, "--json"))
    assert result["extracted"] == len(expected) and not result["failed"] and not result["skipped"], result
    files = {p.relative_to(out).as_posix(): p.read_bytes() for p in out.rglob("*") if p.is_file()}
    assert files == expected, (tag, files)


def check_asar():
    first = "文本预览\n".encode("utf-8")
    second = bytes(range(32))
    directory = {"files": {
        "说明.txt": {"size": len(first), "offset": "0"},
        "资源": {"files": {"场景": {"files": {
            "背景.bin": {"size": len(second), "offset": str(len(first))},
            "别名.bin": {"link": "资源/场景/背景.bin"},
            "外部.bin": {"size": 8, "unpacked": True},
        }}}},
    }}
    index = json.dumps(directory, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    # Chromium Pickle strings use the UTF-8 byte count and four-byte alignment.
    padded = index + bytes(-len(index) % 4)
    header = struct.pack("<4I", 4, len(padded) + 8, len(padded) + 4, len(index))
    path = root / "app.asar"
    path.write_bytes(header + padded + first + second)
    check_archive(path, "ASAR", {"说明.txt": first, "资源/场景/背景.bin": second})
    print("  [PASS] ASAR nested UTF-8 paths, skipped links and external files")


def check_hfa():
    files = {"音声.txt": b"First HFA entry\n", "second.bin": bytes(range(64))}
    index = bytearray()
    payload = bytearray()
    for name, data in files.items():
        index += struct.pack("<96sII24x", name.encode("cp932"), len(payload), len(data))
        payload += data
    path = root / "sample.hfa"
    path.write_bytes(b"HUNEXGGEFA10" + struct.pack("<I", len(files)) + index + payload)
    check_archive(path, "HFA", files)
    print("  [PASS] HFA CP932 filenames, relative offsets and byte-exact extraction")


def tim_block(words, rows, data):
    assert len(data) == words * rows * 2
    return struct.pack("<IHHHH", 12 + len(data), 0, 0, words, rows) + data


def check_tim():
    # RGBA values are compared against the exported uncompressed TGA, including row order.
    red, green, blue = (255, 0, 0, 255), (0, 255, 0, 255), (0, 0, 255, 255)
    clear, black, white = (0, 0, 0, 0), (0, 0, 0, 255), (255, 255, 255, 255)
    expected = [[red, green, blue, clear], [white, black, green, red]]
    words = [0, 0x001F, 0x03E0, 0x7C00, 0x7FFF, 0x8000]
    palette = struct.pack("<6H", *words)
    indices = bytes([1, 2, 3, 0, 4, 5, 2, 1])
    direct = struct.pack("<8H", *(words[i] for i in indices))
    # Three RGB triplets per row leave one padding byte before the next scanline.
    rgb = bytes.fromhex("ff0000 00ff00 0000ff 00 ffffff 000000 00ff00 00")
    for flags, blocks, rows in [
        (8, tim_block(16, 1, palette.ljust(32, b"\0")) + tim_block(1, 2, b"\x21\x03\x54\x12"), expected),
        (9, tim_block(256, 1, palette.ljust(512, b"\0")) + tim_block(2, 2, indices), expected),
        (2, tim_block(4, 2, direct), expected),
        (3, tim_block(5, 2, rgb), [row[:3] for row in expected]),
    ]:
        path = root / f"mode-{flags & 3}.tim"
        path.write_bytes(struct.pack("<II", 0x10, flags) + blocks)
        out = path.with_suffix(".tga")
        cli("convert", path, "-o", out)
        data = out.read_bytes()
        assert data[:3] == b"\0\0\2", (path, data[:18])
        width, height, bits, descriptor = struct.unpack_from("<HHBB", data, 12)
        assert (width, height, bits) == (len(rows[0]), len(rows), 32), (path, data[:18])
        order = rows if descriptor & 0x20 else rows[::-1]
        bgra = b"".join(bytes([b, g, r, a]) for row in order for r, g, b, a in row)
        assert data[18:18 + len(bgra)] == bgra, (path, data[18:].hex(), bgra.hex())
    print("  [PASS] PS1 TIM 4/8/16/24-bit pixels, palettes, transparency and row padding")


def check_leaf():
    source = root / "leaf"
    source.mkdir()
    files = {"小説.txt": "文字列".encode("cp932"), "sample.bin": bytes(range(256)) * 40}
    for name, data in files.items():
        (source / name).write_bytes(data)
    for fmt in ("LAC", "KCAP"):
        tag = "PAK/" + fmt
        archive = root / f"{fmt}.pak"
        cli("create", archive, "--format", tag, source)
        listing = json.loads(cli("list", archive, "--json"))
        assert listing["format"] == tag and listing["count"] == len(files), listing
        out = root / fmt
        cli("extract", archive, "-o", out)
        assert {f.name: f.read_bytes() for f in out.iterdir()} == files
        bad = source / ("長" * 16 + ".txt")
        bad.write_bytes(b"test")
        dest = root / f"{fmt}-invalid.pak"
        failed = subprocess.run([*engine, "create", dest, "--format", tag, source],
                                cwd=root, env=env, capture_output=True, timeout=30)
        assert failed.returncode != 0 and not dest.exists(), (tag, failed)
        bad.unlink()
    print("  [PASS] Leaf LAC and KCAP round trips and CP932 filename limits")


def check_tim2():
    # Odd width, low nibble first, plus a padding nibble. Alpha is 0..128 on some PS2 titles.
    path = root / "palette.tm2"
    header = bytearray(0x40)
    struct.pack_into("<4sBBH", header, 0, b"TIM2", 4, 0, 1)
    struct.pack_into("<IIIHH4BHH", header, 0x10, 0x72, 64, 2, 0x30, 16, 0, 1, 3, 4, 3, 1)
    colors = bytes((255, 0, 0, 64, 0, 255, 0, 127, 0, 0, 255, 128))
    path.write_bytes(header + bytes((0x10, 0x02)) + colors.ljust(64, b"\0"))
    for mode, alpha in [("RGBA", (64, 127, 128)), ("PS2", (128, 254, 255)), ("Opaque", (255, 255, 255))]:
        if mode != "RGBA":
            cli("settings", "set", "TIM2AlphaFormat", mode, "--json")
        out = root / f"palette-{mode}.tga"
        cli("convert", path, "-o", out)
        data = out.read_bytes()
        expected = bytes((0, 0, 255, alpha[0], 0, 255, 0, alpha[1], 255, 0, 0, alpha[2]))
        assert data[18:30] == expected, (mode, data[18:30].hex(), expected.hex())
    print("  [PASS] TIM2 odd-width indexed pixels, nibble order and three alpha modes")


def check_exfs():
    name = "素材/背景.txt"
    names = name.encode("utf-8")
    body = b"EXFS test\n"
    header = struct.pack("<4sIII4q32x", b"EXFS", 1, 1, 1, 80, 32, len(names), 112 + len(names))
    path = root / "data.pack"
    path.write_bytes(header + struct.pack("<4q", 0, len(names), 0, len(body)) + names + body)
    check_archive(path, "PACK/EXFS", {name: body})
    print("  [PASS] EXFS UTF-8 name and payload offsets")


def check_ydg():
    # A 2x1 lossless WebP strip (half-transparent red, opaque blue) and a 1x1 green QOI strip.
    webp = bytes.fromhex("524946461e000000574542505650384c120000002f010000100f10f3bfff0ffc0f0719d1ff00")
    qoi = struct.pack(">4sIIBB", b"qoif", 1, 1, 4, 0) + bytes.fromhex("ff00ff00ff0000000000000001")
    header = struct.pack("<10s6xI12xHH12xI", b"YDG\0YU-RIS", 0x30, 3, 2, 2)
    start = len(header) + 32
    table = struct.pack("<IIHH4x", start, len(webp), 1, 1)
    table += struct.pack("<IIHH4x", start + len(webp), len(qoi), 0, 1)
    path = root / "slices.ydg"
    path.write_bytes(header + table + webp + qoi)
    out = path.with_suffix(".tga")
    cli("convert", path, "-o", out)
    data = out.read_bytes()
    rows = [bytes.fromhex("000000000000ff80ff0000ff"), bytes.fromhex("00ff00ff0000000000000000")]
    assert data[18:42] == b"".join(rows if data[17] & 0x20 else rows[::-1]), data[18:].hex()
    print("  [PASS] YDG WebP and QOI strips, placement and transparency")


def check_ktx():
    # One DXT1 block, all texels use the first RGB565 color (red).
    path = root / "red.ktx"
    path.write_bytes(b"\xabKTX 11\xbb\r\n\x1a\n" + struct.pack(
        "<14IHHI", 0x04030201, 0, 1, 0, 0x83F1, 0x1908, 4, 4, 0, 0, 1, 1, 0, 8, 0xF800, 0, 0))
    out = root / "red.tga"
    cli("convert", path, "-o", out)
    data = out.read_bytes()
    assert data[18:82] == b"\0\0\xff\xff" * 16, data[18:82].hex()
    print("  [PASS] KTX/DXT1 4x4 texture decoded to red pixels")


if __name__ == "__main__":
    engine = [str(Path(arg).resolve()) if Path(arg).is_file() else arg for arg in sys.argv[1:]]
    with tempfile.TemporaryDirectory(prefix="garbro-formats-") as directory:
        root = Path(directory).resolve()
        env = dict(os.environ, HOME=str(root), TMPDIR=str(root), DOTNET_CLI_HOME=str(root))
        check_asar()
        check_hfa()
        check_tim()
        check_leaf()
        check_exfs()
        check_ktx()
        check_ydg()
        check_tim2()
