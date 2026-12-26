# SPDX-License-Identifier: GPL-2.0-only
"""CLI integration checks for GARbro-Mod scheme handlers, XP3 crypts, and codecs."""
from __future__ import annotations

import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import zlib


def cli(*args):
    result = subprocess.run([*engine, *args], cwd=root, env=env, stdin=subprocess.DEVNULL,
                            capture_output=True, text=True, timeout=60)
    assert result.returncode == 0, (args, result.returncode, result.stdout, result.stderr)
    return result.stdout


def lzss_literals(data):
    """Encode bytes as pure LZSS literals (flags byte 0xFF before every 8 bytes)."""
    out = bytearray()
    for i in range(0, len(data), 8):
        chunk = data[i:i + 8]
        out.append(0xFF)
        out.extend(chunk)
    return bytes(out)


def check_database_coverage():
    status = json.loads(cli("status", "--json"))
    assert status["schemeLoaded"] is True, status
    assert (status["schemeSource"], status["schemeVersion"]) == ("GARbro-Mod", 148), status
    assert status["gameFileCount"] == 1235, status
    assert status["appliedSchemeCount"] == 78, status
    assert status["skippedSchemeTags"] == [], status
    assert status["skippedOptionCount"] == 0, status
    assert status["archiveFormats"] >= 653, status
    assert status["audioFormats"] >= 88, status

    xp3 = json.loads(cli("params", "XP3", "--json"))
    xp3_labels = {o["label"] for o in xp3["fields"][0]["options"]}
    assert len(xp3_labels) == 504, len(xp3_labels)
    for expected in [
        "Café Stella to Shinigami no Chou [Steam]",
        "ALIA's CARNIVAL Flowering Sky [Offical Chinese Ver]",
        "Kimi no Tonari de Koishiteru!",
        "xx na Kanojo no Tsukurikata 2",
        "Bakumatsu Jinchuu Houkoku Resshiden Miburo",
        "Ninki Seiyuu [Steam]",
        "Koi de wa Naku - It's not love, but so where near.",
    ]:
        assert expected in xp3_labels, f"Missing XP3 scheme: {expected}"

    cdata = json.loads(cli("params", "DATA/Csystem", "--json"))
    assert len(cdata["fields"][0]["options"]) == 5, cdata
    scene = json.loads(cli("params", "PCK/SCENE", "--json"))
    assert len(scene["fields"][0]["options"]) == 54, scene
    dxa8 = json.loads(cli("params", "DXA8", "--json"))
    assert [f["key"] for f in dxa8["fields"]] == ["title", "password"], dxa8
    title, password = dxa8["fields"]
    assert title["defaultValue"] == title["options"][0]["value"] == ""
    assert any(o["value"] for o in title["options"])
    assert password["kind"] == "password" and password["defaultValue"] == ""
    assert password["enabledWhenEmptyKey"] == "title"
    assert json.loads(cli("params", "BIN/DXLIB")) == dxa8
    matches = json.loads(cli("formats", "--search", "bin/dxlib", "--json"))
    assert [f["tag"] for f in matches] == ["DXA8"]
    print("  [PASS] DXA8 password field, manual selection and BIN/DXLIB alias")
    print("  [PASS] GARbro-Mod database: 78/78 profiles, 0 skipped options, 504 XP3 choices")


def rejected_create(archive, source, reason, *options):
    archive.write_bytes(b"keep existing archive")
    args = ["create", archive, "--format", "XP3", source]
    for value in options:
        args.extend(["--option", value])
    result = subprocess.run([*engine, *args], cwd=root, env=env, stdin=subprocess.DEVNULL,
                            capture_output=True, text=True, timeout=60)
    assert result.returncode != 0 and reason in result.stderr, (result.returncode, result.stderr)
    assert archive.read_bytes() == b"keep existing archive"


def check_write_options():
    access = json.loads(cli("params", "XP3"))["fields"][0]
    creation = json.loads(cli("params", "XP3", "--creation"))["fields"]
    scheme = next(f for f in creation if f["key"] == "scheme")
    readable = {o["value"] for o in access["options"]}
    writable = {o["value"] for o in scheme["options"]}
    assert writable < readable and len(writable) == 433, len(writable)
    assert scheme["defaultValue"] in writable
    sample = root / "sample.txt"
    sample.write_text("test", encoding="utf-8")
    for locale in ("zh_CN.UTF-8", "ja_JP.UTF-8"):
        localized = root / f"{locale}.xp3"
        subprocess.run([*engine, "create", localized, "--format", "XP3", sample,
                        "--option", "scheme=no encryption"], cwd=root, check=True,
                       env=dict(env, LANG=locale, LC_ALL=locale), capture_output=True, timeout=60)
        assert json.loads(cli("list", localized, "--json"))["count"] == 1
    assert "Seirei Tenshou" in writable
    for name in ("Café Stella to Shinigami no Chou [Steam]", "Ninki Seiyuu [Steam]",
                 "11eyes", "Dracu-Riot!", "Fate/Knight Rhapsody ACT 2"):
        assert name in readable - writable, name
        rejected_create(root / "readonly.xp3", sample, "read-only", "scheme=" + name)
    rejected_create(root / "unknown.xp3", sample, "Unknown XP3 scheme", "scheme=unknown-test-name")
    print("  [PASS] XP3 read-only options excluded from creation and rejected before overwrite")


def check_xp3_paths():
    src = root / "xp3_paths"
    subdir = src / ("a" * 128)
    subdir.mkdir(parents=True)
    (src / "notes.txt").write_bytes(b"notes")
    boundary = subdir / ("b" * 121 + "🍏.txt")
    boundary.write_bytes(b"test")
    name = str(boundary.relative_to(src))
    assert len(name.encode("utf-16-le")) == 512
    for version in (1, 2, 3):
        arc = root / f"paths-{version}.xp3"
        cli("create", arc, "--format", "XP3", src, "--option", f"version={version}",
            "--option", "retainStructure=true")
        out = root / f"paths-{version}"
        cli("extract", arc, "-o", out)
        assert (out / name).read_bytes() == b"test"
        assert (out / "notes.txt").read_bytes() == b"notes"
        too_long = subdir / ("c" + boundary.name)
        too_long.write_bytes(b"too long")
        rejected_create(root / "length.xp3", src, "256 UTF-16", f"version={version}", "retainStructure=true")
        too_long.unlink()

    pair = root / "case_pair"
    for folder, filename in (("one", "Sprites.txt"), ("two", "sprites.txt")):
        (pair / folder).mkdir(parents=True)
        (pair / folder / filename).write_bytes(folder.encode())
    rejected_create(root / "case.xp3", pair, "v3 ignores case", "version=3", "retainStructure=false")
    for version, retain, expected in (
        (2, "false", {"Sprites.txt", "sprites.txt"}),
        (3, "true", {"one/Sprites.txt", "two/sprites.txt"}),
    ):
        arc = root / f"case-{version}.xp3"
        cli("create", arc, "--format", "XP3", pair, "--option", f"version={version}",
            "--option", f"retainStructure={retain}")
        assert {e["name"] for e in json.loads(cli("list", arc, "--json"))["entries"]} == expected
    print("  [PASS] XP3 Unicode, 256/257 UTF-16 boundaries and v3 case conflicts")


def check_xp3_v3_and_new_crypts():
    src = root / "xp3_src"
    src.mkdir()
    # Cover the 81,920-byte writer boundary and a partial final buffer.
    payload = bytes((i * 37 + 13) & 0xFF for i in range(122897))
    note = "XP3 暗号テスト\n".encode("utf-8")
    (src / "payload.bin").write_bytes(payload)
    (src / "note.txt").write_bytes(note)

    # XP3 Version 3 (hnfn + MD5 hashed index names)
    v3_arc = root / "test_v3.xp3"
    cli("create", v3_arc, "--format", "XP3", "--option", "version=3", "--option", "scheme=no encryption", src)
    v3_out = root / "xp3_v3_out"
    cli("extract", v3_arc, "-o", v3_out, "--scheme", "no encryption")
    assert {f.name: f.read_bytes() for f in v3_out.iterdir()} == {"payload.bin": payload, "note.txt": note}

    schemes = [
        ("seiten", "Seirei Tenshou"),
        ("honeycomb", "Kimi no Tonari de Koishiteru!"),
        ("kano2", "xx na Kanojo no Tsukurikata 2"),
        ("miburo", "Bakumatsu Jinchuu Houkoku Resshiden Miburo"),
        ("syangrila", "Koi de wa Naku - It's not love, but so where near."),
    ]
    for slug, scheme in schemes:
        arc = root / f"xp3_{slug}.xp3"
        cli("create", arc, "--format", "XP3", "--option", "version=2", "--option", f"scheme={scheme}", src)
        raw_arc = arc.read_bytes()
        assert payload[:256] not in raw_arc, f"{slug} archive payload appears unencrypted!"
        out = root / f"xp3_{slug}_out"
        cli("extract", arc, "-o", out, "--scheme", scheme)
        extracted = {f.name: f.read_bytes() for f in out.iterdir()}
        assert extracted == {"payload.bin": payload, "note.txt": note}, f"{slug} round-trip mismatch"
    print("  [PASS] XP3 v3 (hnfn) and five byte-exact multi-buffer XP3 round-trips")


def check_cyberworks_2():
    cw_dir = root / "cw2"
    cw_dir.mkdir()
    body = b"Cyberworks v2024 reversed-decimal TOC payload!\n" * 4
    # ArcIndexReader2 entry: entry_size(4) + id(4) + unpacked(4) + offset(4) + size(4) + type(2) + unk(4) + arc_idx(1)
    toc_plain = struct.pack("<IIIII2sIB", 0x17, 1, len(body), 0, len(body), b"tx", 0, 0)
    toc_lzss = lzss_literals(toc_plain)

    def encode_rev_dec(val, length=8):
        digits = f"{val:0{length}d}"[::-1]
        return bytes((ord(ch) - ord("0")) ^ 0x7F for ch in digits)

    (cw_dir / "Arc01.dat").write_bytes(encode_rev_dec(len(toc_plain)) + encode_rev_dec(len(toc_lzss)) + toc_lzss)
    arc_path = cw_dir / "Arc04.dat"
    arc_path.write_bytes(body)

    listing = json.loads(cli("list", arc_path, "--scheme", "ignore encryption", "--json"))
    assert listing["format"] == "ARC/Cyberworks/2" and listing["count"] == 1, listing
    out = root / "cw2_out"
    cli("extract", arc_path, "-o", out, "--scheme", "ignore encryption")
    assert (out / "000001.tx").read_bytes() == body
    print("  [PASS] ARC/Cyberworks/2 reversed-decimal TOC and offset/size order")


def check_cyberworks_data():
    d_dir = root / "cw_data"
    d_dir.mkdir()
    body = b"TinkerBell Resources Data01 entry\n" * 3
    # Data00.dat: count=2; arc 0 has 0 entries; arc 1 has 1 unpacked entry
    toc = bytearray()
    toc += struct.pack("<I", 2)
    toc += struct.pack("<III", 0, 0, 0)  # arc 0: 0 entries, 0 chunkA, 0 chunkB
    toc += struct.pack("<I", 1)          # arc 1: 1 entry
    toc += struct.pack("<III", 0, len(body), 0)  # unpacked=0 (uncompressed), size, offset
    toc += struct.pack("<II", 0, 0)      # chunkA=0, chunkB=0
    (d_dir / "Data00.dat").write_bytes(toc)
    arc_path = d_dir / "Data01.dat"
    arc_path.write_bytes(body)

    listing = json.loads(cli("list", arc_path, "--scheme", "ignore encryption", "--json"))
    assert listing["format"] == "DATA/Csystem" and listing["count"] == 1, listing
    out = root / "cw_data_out"
    cli("extract", arc_path, "-o", out, "--scheme", "ignore encryption")
    assert (out / "0000").read_bytes() == body
    print("  [PASS] DATA/Csystem Data00.dat index and Data01.dat extraction")


def dx8_key_bytes(keyword: bytes) -> bytes:
    if len(keyword) < 4:
        keyword = keyword + b"DXLIBARC"
    odd = keyword[0::2]
    even = keyword[1::2]
    c0 = zlib.crc32(odd) & 0xFFFFFFFF
    c1 = zlib.crc32(even) & 0xFFFFFFFF
    return struct.pack("<II", c0, c1)[:7]


def dx_xor(data: bytes, offset: int, key: bytes) -> bytes:
    if not key:
        return data
    klen = len(key)
    return bytes(b ^ key[(offset + i) % klen] for i, b in enumerate(data))


def build_dxa8(path: Path, filename: str, body: bytes, password: bytes | None, codepage=65001):
    encoding = "utf-8" if codepage == 65001 else "cp932"
    encoded_upper = filename.upper().encode(encoding)
    up = encoded_upper + b"\0"
    up_padded = up + bytes(-len(up) % 4)
    orig = filename.encode(encoding) + b"\0"
    name_rec = struct.pack("<HH", len(up_padded) // 4, 0) + up_padded + orig

    file_table_off = len(name_rec)
    # 0x48-byte V8 file entry: name_off(8), attr(8), times(24), offset(8), size(8), packed(8), huffman(8)
    file_entry = struct.pack("<QQ24xQQqq", 0, 0x20, 0, len(body), -1, -1)
    dir_table_off = file_table_off + len(file_entry)
    # Root dir entry: DirOffset(-1), ParentDirOffset(-1), FileCount(1), FileTable(0)
    dir_entry = struct.pack("<qqqq", -1, -1, 1, 0)
    index_blob = name_rec + file_entry + dir_entry

    base_offset = 0x40
    index_offset = base_offset + len(body)
    if password is None:
        flags = 1 | 2  # DXA_FLAG_NO_KEY | DXA_FLAG_NO_HEAD_PRESS
        enc_body = body
        enc_index = index_blob
    else:
        flags = 2  # encrypted, DXA_FLAG_NO_HEAD_PRESS
        hdr_key = dx8_key_bytes(password)
        ent_key = dx8_key_bytes(password + encoded_upper)
        enc_index = dx_xor(index_blob, 0, hdr_key)
        enc_body = dx_xor(body, len(body), ent_key)

    header = bytearray(base_offset)
    struct.pack_into("<IIqqqqIIB", header, 0, 0x00085844, len(index_blob), base_offset,
                     index_offset, file_table_off, dir_table_off, codepage, flags, 0xFF)
    path.write_bytes(bytes(header) + enc_body + enc_index)


def check_dxa8():
    body = b"DxLib v8 archive test payload!\n" * 20
    # 1) Unencrypted DXA8 (DXA_FLAG_NO_KEY | DXA_FLAG_NO_HEAD_PRESS)
    plain_arc = root / "plain_v8.dxa"
    build_dxa8(plain_arc, "hello.txt", body, password=None)
    listing = json.loads(cli("list", plain_arc, "--json"))
    assert listing["format"] == "DXA8" and listing["count"] == 1, listing
    out1 = root / "dxa8_plain_out"
    cli("extract", plain_arc, "-o", out1)
    assert (out1 / "hello.txt").read_bytes() == body

    # 2) DxKey8-encrypted DXA8
    enc_arc = root / "enc_v8.dxa"
    build_dxa8(enc_arc, "secret.txt", body, password=b"testkey8")
    listing2 = json.loads(cli("list", enc_arc, "--password", "testkey8", "--json"))
    assert listing2["format"] == "DXA8" and listing2["count"] == 1, listing2
    out2 = root / "dxa8_enc_out"
    cli("extract", enc_arc, "-o", out2, "--password", "testkey8")
    assert (out2 / "secret.txt").read_bytes() == body
    print("  [PASS] DXA8 unencrypted and DxKey8-encrypted archives")

    # Generate each fixture independently of the reader, with a known test password.
    for codepage, codec in ((65001, "utf-8"), (932, "cp932"), (0, "cp932"), (0x7FFFFFFF, "cp932")):
        password = "秘密鍵"
        name = "音声.txt"
        archive = root / f"locale-{codepage}.dxa"
        build_dxa8(archive, name, body, password.encode(codec), codepage)
        target = root / f"locale-{codepage}"
        cli("extract", archive, "-o", target, "--password", password)
        assert (target / name).read_bytes() == body, codepage
    print("  [PASS] DXA8 Unicode passwords and filenames, CP932, UTF-8 and invalid code pages")


def check_anchor_fcd():
    # Generate a valid tiny WAV, convert to OGG via garbro-cli, wrap in FCD v2 (count=0)
    wav_path = root / "tone.wav"
    samples = struct.pack("<2205h", *([0, 4000, 0, -4000] * 551 + [0]))
    wav_path.write_bytes(
        b"RIFF" + struct.pack("<I", 36 + len(samples)) + b"WAVEfmt "
        + struct.pack("<IHHIIHH", 16, 1, 1, 22050, 44100, 2, 16)
        + b"data" + struct.pack("<I", len(samples)) + samples
    )
    ogg_path = root / "tone.ogg"
    cli("convert", wav_path, "-o", ogg_path, "--format", "OGG")
    ogg_bytes = ogg_path.read_bytes()
    assert ogg_bytes.startswith(b"OggS")

    fcd_path = root / "sample.fcd"
    fcd_path.write_bytes(b"FCD\0" + struct.pack(">HHI", 2, 0, 0x0C) + ogg_bytes)
    info = json.loads(cli("info", fcd_path, "--json"))
    assert info["kind"] == "audio", info
    wav_out = root / "sample_fcd.wav"
    cli("convert", fcd_path, "-o", wav_out, "--format", "WAV")
    assert wav_out.read_bytes().startswith(b"RIFF")
    print("  [PASS] aNCHOR FCD v2 audio identification and WAV decoding")


def check_siglus_scene():
    default_key = bytes([
        0x70, 0xF8, 0xA6, 0xB0, 0xA1, 0xA5, 0x28, 0x4F, 0xB5, 0x2F, 0x48, 0xFA, 0xE1, 0xE9, 0x4B, 0xDE,
        0xB7, 0x4F, 0x62, 0x95, 0x8B, 0xE0, 0x03, 0x80, 0xE7, 0xCF, 0x0F, 0x6B, 0x92, 0x01, 0xEB, 0xF8,
        0xA2, 0x88, 0xCE, 0x63, 0x04, 0x38, 0xD2, 0x6D, 0x8C, 0xD2, 0x88, 0x76, 0xA7, 0x92, 0x71, 0x8F,
        0x4E, 0xB6, 0x8D, 0x01, 0x79, 0x88, 0x83, 0x0A, 0xF9, 0xE9, 0x2C, 0xDB, 0x67, 0xDB, 0x91, 0x14,
        0xD5, 0x9A, 0x4E, 0x79, 0x17, 0x23, 0x08, 0x96, 0x0E, 0x1D, 0x15, 0xF9, 0xA5, 0xA0, 0x6F, 0x58,
        0x17, 0xC8, 0xA9, 0x46, 0xDA, 0x22, 0xFF, 0xFD, 0x87, 0x12, 0x42, 0xFB, 0xA9, 0xB8, 0x67, 0x6C,
        0x91, 0x67, 0x64, 0xF9, 0xD1, 0x1E, 0xE4, 0x50, 0x64, 0x6F, 0xF2, 0x0B, 0xDE, 0x40, 0xE7, 0x47,
        0xF1, 0x03, 0xCC, 0x2A, 0xAD, 0x7F, 0x34, 0x21, 0xA0, 0x64, 0x26, 0x98, 0x6C, 0xED, 0x69, 0xF4,
        0xB5, 0x23, 0x08, 0x6E, 0x7D, 0x92, 0xF6, 0xEB, 0x93, 0xF0, 0x7A, 0x89, 0x5E, 0xF9, 0xF8, 0x7A,
        0xAF, 0xE8, 0xA9, 0x48, 0xC2, 0xAC, 0x11, 0x6B, 0x2B, 0x33, 0xA7, 0x40, 0x0D, 0xDC, 0x7D, 0xA7,
        0x5B, 0xCF, 0xC8, 0x31, 0xD1, 0x77, 0x52, 0x8D, 0x82, 0xAC, 0x41, 0xB8, 0x73, 0xA5, 0x4F, 0x26,
        0x7C, 0x0F, 0x39, 0xDA, 0x5B, 0x37, 0x4A, 0xDE, 0xA4, 0x49, 0x0B, 0x7C, 0x17, 0xA3, 0x43, 0xAE,
        0x77, 0x06, 0x64, 0x73, 0xC0, 0x43, 0xA3, 0x18, 0x5A, 0x0F, 0x9F, 0x02, 0x4C, 0x7E, 0x8B, 0x01,
        0x9F, 0x2D, 0xAE, 0x72, 0x54, 0x13, 0xFF, 0x96, 0xAE, 0x0B, 0x34, 0x58, 0xCF, 0xE3, 0x00, 0x78,
        0xBE, 0xE3, 0xF5, 0x61, 0xE4, 0x87, 0x7C, 0xFC, 0x80, 0xAF, 0xC4, 0x8D, 0x46, 0x3A, 0x5D, 0xD0,
        0x36, 0xBC, 0xE5, 0x60, 0x77, 0x68, 0x08, 0x4F, 0xBB, 0xAB, 0xE2, 0x78, 0x07, 0xE8, 0x73, 0xBF,
    ])
    script_plain = b"SiglusEngine synthetic scene script body.\n"
    # G00Reader.LzDecompress(..., 2, 1): uint32 packed_size, uint32 unpacked_size, then 0xFF + 8 literal bytes
    lz_body = lzss_literals(script_plain)
    packed_entry = struct.pack("<II", 8 + len(lz_body), len(script_plain)) + lz_body
    enc_entry = bytes(b ^ default_key[i & 0xFF] for i, b in enumerate(packed_entry))

    name_str = "intro"
    name_utf16 = name_str.encode("utf-16le")
    name_index_off = 0x5C
    name_data_off = name_index_off + 8
    pos_table_off = name_data_off + len(name_utf16)
    data_off = pos_table_off + 8

    header = bytearray(0x5C)
    struct.pack_into("<I", header, 0x00, 0x5C)
    struct.pack_into("<II", header, 0x34, name_index_off, 1)
    struct.pack_into("<II", header, 0x3C, name_data_off, 1)
    struct.pack_into("<II", header, 0x44, pos_table_off, 1)
    struct.pack_into("<II", header, 0x4C, data_off, 1)
    struct.pack_into("<I", header, 0x54, 0)  # no extra key

    pck = (
        bytes(header)
        + struct.pack("<II", 0, len(name_str))
        + name_utf16
        + struct.pack("<II", 0, len(enc_entry))
        + enc_entry
    )
    pck_path = root / "Scene.pck"
    pck_path.write_bytes(pck)

    listing = json.loads(cli("list", pck_path, "--json"))
    assert listing["format"] == "PCK/SCENE" and listing["count"] == 1, listing
    out = root / "scene_out"
    cli("extract", pck_path, "-o", out)
    assert (out / "intro.ss").read_bytes() == script_plain
    print("  [PASS] PCK/SCENE SiglusEngine script archive decryption and LZ decompression")


if __name__ == "__main__":
    engine = [str(Path(arg).resolve()) if Path(arg).is_file() else arg for arg in sys.argv[1:]]
    with tempfile.TemporaryDirectory(prefix="garbro-schemes-") as directory:
        root = Path(directory).resolve()
        env = dict(os.environ, HOME=str(root), TMPDIR=str(root), DOTNET_CLI_HOME=str(root))
        check_database_coverage()
        check_write_options()
        check_xp3_paths()
        check_xp3_v3_and_new_crypts()
        check_cyberworks_2()
        check_cyberworks_data()
        check_dxa8()
        check_anchor_fcd()
        check_siglus_scene()
