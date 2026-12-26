# SPDX-License-Identifier: GPL-2.0-only
"""Check Unity SpVM DAT/INF pairs with a small, synthetic MS-NRBF object graph."""
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile


def text(value):
    """NRBF LengthPrefixedString uses a 7-bit encoded UTF-8 byte count."""
    data = value.encode("utf-8")
    size = len(data)
    prefix = bytearray()
    while size >= 128:
        prefix.append((size & 127) | 128)
        size >>= 7
    return bytes(prefix) + bytes([size]) + data


def make_inf(name, offset, size, backing_fields):
    assembly = "Assembly-CSharp, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null"
    item = "SpVM.Library.LinkerInfo"
    collection = "System.Collections.Generic.List`1[[" + item + ", " + assembly + "]]"
    # Stream header, then BinaryLibrary #2.
    data = bytearray(struct.pack("<Biiii", 0, 1, -1, 1, 0))
    data += struct.pack("<Bi", 12, 2) + text(assembly)

    # SystemClassWithMembersAndTypes #1: List<T> points to array #3.
    data += struct.pack("<Bi", 4, 1) + text(collection) + struct.pack("<i", 3)
    data += text("_items") + text("_size") + text("_version")
    data += bytes([4, 0, 0]) + text(item + "[]") + struct.pack("<iBB", 2, 8, 8)
    data += struct.pack("<Biii", 9, 3, 1, 1)

    # BinaryArray #3: one reference to #4 and three unused null slots.
    data += struct.pack("<BiBiiB", 7, 3, 0, 1, 4, 4) + text(item) + struct.pack("<i", 2)
    data += struct.pack("<BiBB", 9, 4, 13, 3)

    # ClassWithMembersAndTypes #4: string name, Int32 offset and Int32 size.
    data += struct.pack("<Bi", 5, 4) + text(item) + struct.pack("<i", 3)
    for field in ("name", "offset", "size"):
        data += text(f"<{field}>k__BackingField" if backing_fields else field)
    data += bytes([1, 0, 0, 8, 8]) + struct.pack("<i", 2)
    data += struct.pack("<Bi", 6, 5) + text(name) + struct.pack("<iiB", offset, size, 11)
    return bytes(data)


def cli(*args, expected=0):
    result = subprocess.run([*engine, *args], cwd=root, env=env, stdin=subprocess.DEVNULL,
                            capture_output=True, text=True, timeout=30)
    assert result.returncode == expected, (args, result.returncode, result.stdout, result.stderr)
    return result


def check_pair(backing_fields):
    dat = root / "SampleDAT.bytes"
    inf = root / "SampleINF.bytes"
    prefix, content = b"unused prefix", bytes(range(64))
    name = "見本.bin"
    dat.write_bytes(prefix + content)
    inf.write_bytes(make_inf(name, len(prefix), len(content), backing_fields))

    listing = json.loads(cli("list", dat, "--json").stdout)
    assert listing["format"] == "BYTES/UNITY" and listing["count"] == 1, listing
    entry, = listing["entries"]
    assert (entry["name"], entry["offset"], entry["size"]) == (name, len(prefix), len(content)), entry

    out = root / ("properties" if backing_fields else "fields")
    summary = json.loads(cli("extract", dat, "-o", out, "--json").stdout)
    assert summary["extracted"] == 1 and not summary["failed"] and not summary["skipped"], summary
    assert (out / name).read_bytes() == content

    # The valid entry ends at EOF. Changing just the size by one must reject the pair.
    inf.write_bytes(make_inf(name, len(prefix), len(content) + 1, backing_fields))
    rejected = cli("list", dat, "--json", expected=1)
    assert rejected.stderr.strip() and not rejected.stdout.strip(), rejected


if __name__ == "__main__":
    engine = [str(Path(arg).resolve()) if Path(arg).is_file() else arg for arg in sys.argv[1:]]
    with tempfile.TemporaryDirectory(prefix="garbro-spvm-") as directory:
        root = Path(directory).resolve()
        env = dict(os.environ, HOME=str(root), TMPDIR=str(root), DOTNET_CLI_HOME=str(root))
        check_pair(backing_fields=True)
        check_pair(backing_fields=False)
    print("  [PASS] SpVM NRBF properties and fields, spare list capacity, exact extraction and DAT bounds")
