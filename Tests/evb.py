# SPDX-License-Identifier: GPL-2.0-only
"""Synthetic standalone EVB archives. No executable containers or external tools."""
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile


# Checked against apultra_decompress at 8f340057d7402c10da3d9c76c599f9ab83b8a22d.
# Literals, short and single-byte matches, zero, overlapping and repeated matches.
BLOCKS = [
    (bytes.fromhex("41 c0 00"), b"A"),
    (bytes.fromhex("41 6e 42 05 1c b0 00"), b"ABABA\0A"),
    (bytes.fromhex("5a a1 01 58 06 00"), b"ZZZZZXXX"),
    (bytes.fromhex("5a a2 01 0c 02 00"), b"ZZZZZZZZZ"),
    (bytes.fromhex("48 30 69 21 00"), b"Hi!"),
]


def packed(blocks):
    table = b"".join(struct.pack("<I8x", len(data)) for data in blocks)
    return struct.pack("<I4x", 8 + len(table)) + table + b"".join(blocks)


def record(name, kind, children=0):
    return struct.pack("<12xI", children) + name.encode("utf-16le") + struct.pack("<HB", 0, kind)


def file_node(name, size, unpacked=None):
    return record(name, 2) + struct.pack("<2xI43xI", size if unpacked is None else unpacked, size)


def archive(roots, records, data):
    header = bytearray(0x4F)
    header[:4] = b"EVB\0"
    struct.pack_into("<I", header, 0x40, len(header) + len(records) + 4 - 0x44)
    header[0x4C:] = roots.to_bytes(3, "little")
    return header + records + bytes(4) + data


def test(root, engine):
    def run(*args, success=True):
        env = dict(os.environ, HOME=str(root), TMPDIR=str(root), DOTNET_CLI_HOME=str(root))
        result = subprocess.run([*engine, *args], cwd=root, env=env, stdin=subprocess.DEVNULL,
                                capture_output=True, text=True, timeout=15)
        assert result.returncode == (0 if success else 1), (args, result)
        return result.stdout

    plain = b"plain\n"
    compressed = packed([b for b, _ in BLOCKS])
    expected = b"".join(data for _, data in BLOCKS)
    folder = record("資料", 3, 2) + bytes(25)
    index = (folder + file_node("名前.txt", len(plain)) + file_node("blocks.bin", len(compressed), len(expected))
             + file_node("last.bin", 1))
    path = root / "sample.evb"
    path.write_bytes(archive(2, index, plain + compressed + b"!"))
    listing = json.loads(run("list", path, "--json"))
    assert listing["format"] == "EVB" and listing["count"] == 3, listing
    target = root / "out"
    result = json.loads(run("extract", path, "-o", target, "--json"))
    assert result["extracted"] == 3 and result["failed"] == 0, result
    assert (target / "資料/名前.txt").read_bytes() == plain
    assert (target / "資料/blocks.bin").read_bytes() == expected
    assert (target / "last.bin").read_bytes() == b"!"

    # No missing children, unterminated names or incomplete payloads.
    for bad in [archive(1, folder + file_node("only", 1), b"x"),
                archive(1, bytes(16) + b"x\0" * 256, b""),
                archive(1, file_node("missing", 2), b"x")]:
        path.write_bytes(bad)
        run("list", path, "--json", success=False)

    # A failed block must not leave partially extracted data.
    for data, size in [(bytes(23), 4), (compressed, len(expected) - 1),
                       (compressed, len(expected) + 1), (packed([b"A\xc0\xfe"]), 3),
                       (packed([b"A\x80\x00"]), 4)]:
        path.write_bytes(archive(1, file_node("invalid.bin", len(data), size), data))
        result = json.loads(run("extract", path, "-o", target, "--json", success=False))
        assert result["failed"] == 1 and not (target / "invalid.bin").exists(), result
    print("  [PASS] EVB names, nested files, independent compressed blocks and malformed data")


if __name__ == "__main__":
    command = [str(Path(arg).resolve()) if Path(arg).is_file() else arg for arg in sys.argv[1:]]
    with tempfile.TemporaryDirectory(prefix="garbro-evb-") as directory:
        test(Path(directory).resolve(), command)
