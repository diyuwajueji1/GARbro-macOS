#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET_BIN="${DOTNET_BIN:-$ROOT_DIR/.dotnet/dotnet}"
if [[ ! -x "$DOTNET_BIN" ]]; then
    DOTNET_BIN="$(command -v dotnet || true)"
fi

APP_BUNDLE="$ROOT_DIR/dist/GARbro.app"
APP_CLI="$APP_BUNDLE/Contents/MacOS/garbro-cli"
DIST_CLI="$ROOT_DIR/dist/engine/garbro-cli"

if [[ -x "$APP_CLI" ]]; then
    CLI_CMD=("$APP_CLI")
elif [[ -x "$DIST_CLI" ]]; then
    CLI_CMD=("$DIST_CLI")
else
    CLI_CMD=("$DOTNET_BIN" "$ROOT_DIR/MacEngine/bin/Release/net10.0/osx-arm64/garbro-cli.dll")
fi

echo "=== 1. Engine Status & Formats.dat Scheme DB ==="
if [[ "${CLI_CMD[0]}" == "$APP_CLI" || "${CLI_CMD[0]}" == "$DIST_CLI" ]]; then
    # Verify zero-dependency self-contained startup without DOTNET_ROOT
    env -i PATH=/usr/bin:/bin "${CLI_CMD[@]}" status
else
    "${CLI_CMD[@]}" status
fi

echo ""
echo "=== 2. Verify Formats.dat Populated Known Game Schemes ==="
for tag in XP3 INT YPF NPA PACK/QLIE WAR; do
    count=$("${CLI_CMD[@]}" params "$tag" | awk '/"label"/ { n++ } END { print n+0 }')
    [[ "$count" -gt 0 ]] || { echo "No parameters for $tag" >&2; exit 1; }
    printf "  %-10s : %d option/field entries\n" "$tag" "$count"
done

echo ""
echo "=== 3. Verify ArcExtra (Experimental) Handlers Registered ==="
formats=$("${CLI_CMD[@]}" formats)
for tag in WEBP OPUS RGSSAD RPGMVP RPGMVO IPT SXSTORAGE EXE; do
    printf '%s\n' "$formats" | awk -v tag="$tag" '$3 == tag { print; found=1 } END { exit !found }' ||
        { echo "Missing format $tag" >&2; exit 1; }
done

echo ""
echo "=== 4. Automated End-to-End Archive, Image, Audio, ArcExtra, Security & RPC Tests ==="
python3 - "${CLI_CMD[@]}" <<'PY'
import json, math, os, shutil, struct, subprocess, sys, tempfile, wave, zipfile, zlib

cli_cmd = sys.argv[1:]
work = tempfile.mkdtemp(prefix="garbro-macos-test-")

def run(*args):
    r = subprocess.run([*cli_cmd, *args], capture_output=True, text=True)
    if r.returncode != 0:
        raise RuntimeError(f"CLI failed {args}:\nSTDOUT:\n{r.stdout}\nSTDERR:\n{r.stderr}")
    return r.stdout

def png_chunk(ctype, data):
    return struct.pack(">I", len(data)) + ctype + data + struct.pack(">I", zlib.crc32(ctype + data) & 0xFFFFFFFF)

def make_vp8l_1x1(r, g, b, a):
    """Build a valid RFC 9649 lossless VP8L WebP containing a single 1x1 RGBA pixel."""
    bits = []
    def put(val, n):
        for i in range(n):
            bits.append((val >> i) & 1)
    # 1x1, alpha_is_used=1, version=0
    put(0, 14)  # width - 1
    put(0, 14)  # height - 1
    put(1, 1)   # alpha_is_used
    put(0, 3)   # version
    put(0, 1)   # no transforms
    put(0, 1)   # no color cache
    put(0, 1)   # no meta prefix codes
    # 5 single-symbol simple prefix codes: G, R, B, A, Distance
    for sym in (g, r, b, a):
        put(1, 1)   # is_simple
        put(0, 1)   # num_symbols - 1 = 0
        put(1, 1)   # is_first_8bits = 1
        put(sym, 8)
    # Distance single symbol = 0 (1-bit symbol)
    put(1, 1)
    put(0, 1)
    put(0, 1)
    put(0, 1)
    payload = bytearray([0x2F])
    for i in range(0, len(bits), 8):
        byte = 0
        for j in range(min(8, len(bits) - i)):
            byte |= bits[i + j] << j
        payload.append(byte)
    vp8l = b"VP8L" + struct.pack("<I", len(payload)) + bytes(payload)
    if len(payload) & 1:
        vp8l += b"\x00"
    return b"RIFF" + struct.pack("<I", 4 + len(vp8l)) + b"WEBP" + vp8l

def make_minimal_pe32_with_rcdata(payload_bytes):
    """Build a minimal valid PE32 executable containing one RT_RCDATA (#10) resource."""
    # DOS header (0x00..0x7F), PE header at 0x80, .rsrc section at file offset 0x200 (RVA 0x1000)
    buf = bytearray(0x200)
    buf[0:2] = b"MZ"
    struct.pack_into("<I", buf, 0x3C, 0x80)
    pe = 0x80
    buf[pe:pe+4] = b"PE\0\0"
    # COFF FileHeader: Machine=0x14C (x86), NumberOfSections=1, SizeOfOptionalHeader=0xE0
    struct.pack_into("<HHIIIHH", buf, pe + 4, 0x014C, 1, 0, 0, 0, 0xE0, 0x0102)
    opt = pe + 24
    struct.pack_into("<H", buf, opt, 0x010B)  # PE32 magic
    struct.pack_into("<I", buf, opt + 92, 16)  # NumberOfRvaAndSizes
    # DataDirectory[2] = Resource Table (offset opt + 96 + 2*8 = opt + 112)
    rsrc_rva = 0x1000
    # Build .rsrc tree: Type(#10) -> Name(#1) -> Lang(0x0409) -> DataEntry -> payload
    # Offsets within .rsrc section:
    # 0x00: Root Dir (16B) + 1 entry (8B) = 24B
    # 0x18: Type Dir (16B) + 1 entry (8B) = 24B
    # 0x30: Name Dir (16B) + 1 entry (8B) = 24B
    # 0x48: DataEntry (16B) -> DataRVA = rsrc_rva + 0x58, Size = len(payload_bytes)
    # 0x58: payload_bytes
    rsrc = bytearray(0x58 + len(payload_bytes))
    # Root dir: 0 named, 1 id entry (#10 -> subdir 0x18)
    struct.pack_into("<IIHHHH", rsrc, 0x00, 0, 0, 0, 0, 0, 1)
    struct.pack_into("<II", rsrc, 0x10, 10, 0x80000000 | 0x18)
    # Type dir: 0 named, 1 id entry (#1 -> subdir 0x30)
    struct.pack_into("<IIHHHH", rsrc, 0x18, 0, 0, 0, 0, 0, 1)
    struct.pack_into("<II", rsrc, 0x28, 1, 0x80000000 | 0x30)
    # Name dir: 0 named, 1 id entry (0x0409 -> DataEntry 0x48)
    struct.pack_into("<IIHHHH", rsrc, 0x30, 0, 0, 0, 0, 0, 1)
    struct.pack_into("<II", rsrc, 0x40, 0x0409, 0x48)
    # DataEntry
    struct.pack_into("<IIII", rsrc, 0x48, rsrc_rva + 0x58, len(payload_bytes), 0, 0)
    rsrc[0x58:0x58 + len(payload_bytes)] = payload_bytes

    struct.pack_into("<II", buf, opt + 112, rsrc_rva, len(rsrc))
    # Section header (.rsrc) at opt + 0xE0 = 0x178
    sec = opt + 0xE0
    buf[sec:sec+8] = b".rsrc\0\0\0"
    raw_size = ((len(rsrc) + 0x1FF) // 0x200) * 0x200
    struct.pack_into("<IIIIIIHHI", buf, sec + 8, len(rsrc), rsrc_rva, raw_size, 0x200, 0, 0, 0, 0, 0x40000040)
    padded_rsrc = bytes(rsrc) + b"\x00" * (raw_size - len(rsrc))
    return bytes(buf) + padded_rsrc

try:
    src = os.path.join(work, "src")
    os.makedirs(os.path.join(src, "cg"), exist_ok=True)
    os.makedirs(os.path.join(src, "voice"), exist_ok=True)
    os.makedirs(os.path.join(src, "script"), exist_ok=True)

    # 1) Create a 16x16 straight-alpha RGBA PNG (including alpha=0 pixels with non-zero RGB!)
    w, h = 16, 16
    rows = bytearray()
    for y in range(h):
        rows.append(0)
        for x in range(w):
            if x < 4 and y < 4:
                r, g, b, a = 200, 100, 50, 0
            elif x < 8:
                r, g, b, a = x * 30, y * 15, 220, 128
            else:
                r, g, b, a = x * 15, y * 15, 40, 255
            rows.extend([r, g, b, a])

    ihdr = struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)
    png_bytes = b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", ihdr) + png_chunk(b"IDAT", zlib.compress(bytes(rows))) + png_chunk(b"IEND", b"")
    png_in = os.path.join(src, "cg", "sprite_テスト.png")
    with open(png_in, "wb") as f:
        f.write(png_bytes)

    # 2) Create a 44100 Hz stereo 16-bit PCM WAV
    wav_in = os.path.join(src, "voice", "bgm.wav")
    with wave.open(wav_in, "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(44100)
        frames = bytearray()
        for i in range(4410):
            s = int(16000 * math.sin(2 * math.pi * 440 * i / 44100))
            frames.extend(struct.pack("<hh", s, s))
        wf.writeframes(bytes(frames))

    # 3) Create a Shift-JIS (CP932) visual novel script
    sjis_text = "「おはよう、今日もいい天気だね！」\r\n*start\r\n@bg storage=\"cg/sprite\"\r\n"
    ks_in = os.path.join(src, "script", "scene01.ks")
    with open(ks_in, "wb") as f:
        f.write(sjis_text.encode("cp932"))

    # 4) Verify create -> list -> extract byte-exact round-trip across 6 writable archive formats
    for fmt, ext in [("XP3", ".xp3"), ("ZIP", ".zip"), ("RPA", ".rpa"), ("NSA", ".nsa"), ("SAR", ".sar"), ("YPF", ".ypf")]:
        arc = os.path.join(work, f"sample_{fmt.lower()}{ext}")
        extra = []
        if fmt == "XP3":
            extra = ["--option", "retainStructure=true"]
        elif fmt == "YPF":
            extra = ["--option", "key=5A", "--option", "version=122"]
        run("create", arc, "--format", fmt, src, *extra)
        lst = json.loads(run("list", arc, "--json"))
        arc_fmt = lst["format"]
        cnt = lst["count"]
        assert cnt == 3, f"{fmt}: expected 3 entries, got {cnt}"

        out_dir = os.path.join(work, f"ext_{fmt.lower()}")
        run("extract", arc, "-o", out_dir)
        for rel in ["cg/sprite_テスト.png", "voice/bgm.wav", "script/scene01.ks"]:
            base = os.path.basename(rel).lower()
            found = []
            for dp, _, fns in os.walk(out_dir):
                for fn in fns:
                    if fn.lower() == base:
                        found.append(os.path.join(dp, fn))
            assert found, f"{fmt}: missing extracted file {rel}"
            with open(os.path.join(src, rel), "rb") as f1, open(found[0], "rb") as f2:
                b1, b2 = f1.read(), f2.read()
                assert b1 == b2, f"{fmt}: byte mismatch on {rel} ({len(b1)} vs {len(b2)})"
        print(f"  [PASS] {fmt}: create -> list ({arc_fmt}, {cnt} entries) -> byte-exact extract (PNG + WAV + Shift-JIS)")

    # 4b) Verify CxEncryption (OnDeserialized callback in Formats.dat v148) AND >128KB zlib-compressed
    #     multi-chunk extraction (guards against .NET 6+ DeflateStream partial-read truncation in ZLibStream/Xp3Stream)
    big_tjs = os.path.join(src, "script", "big_window.tjs")
    big_payload = ("// GARbro .NET 10 ZLibStream full-read regression check\r\n" * 4500).encode("utf-8")
    assert len(big_payload) > 200_000
    with open(big_tjs, "wb") as f:
        f.write(big_payload)
    cx_scheme = "9 -Nine- Kokonotsu Kokonoka Kokonoiro"
    cx_xp3 = os.path.join(work, "sample_cx_nine.xp3")
    run("create", cx_xp3, "--format", "XP3", src, "--option", f"scheme={cx_scheme}", "--option", "retainStructure=true", "--option", "compressContents=true")
    cx_out = os.path.join(work, "ext_cx_nine")
    run("extract", cx_xp3, "-o", cx_out, "--scheme", cx_scheme)
    for rel in ["cg/sprite_テスト.png", "voice/bgm.wav", "script/scene01.ks", "script/big_window.tjs"]:
        base = os.path.basename(rel).lower()
        found = [os.path.join(dp, fn) for dp, _, fns in os.walk(cx_out) for fn in fns if fn.lower() == base]
        assert found, f"CxEncryption XP3: missing extracted file {rel}"
        with open(os.path.join(src, rel), "rb") as f1, open(found[0], "rb") as f2:
            b1, b2 = f1.read(), f2.read()
            assert b1 == b2, f"CxEncryption XP3: byte mismatch on {rel} ({len(b1)} vs {len(b2)})"
    os.remove(big_tjs)
    print(f"  [PASS] XP3 CxEncryption ({cx_scheme}) + 250KB zlib full-read: byte-exact decrypt verified")

    # 5) Image conversions: PNG -> TGA, BMP, TIFF, JPEG, and TGA -> PNG round-trip
    for tgt in ["TGA", "BMP", "TIFF", "JPEG"]:
        out_img = os.path.join(work, f"conv.{tgt.lower()}")
        run("convert", png_in, "-o", out_img, "--format", tgt)
        info = json.loads(run("info", out_img, "--json"))
        assert info["width"] == 16 and info["height"] == 16, f"Bad dimensions for {tgt}: {info}"
        print(f"  [PASS] Convert PNG -> {tgt}: {info['width']}x{info['height']} {info['bpp']}bpp ({info['size']} bytes)")

    rt_png = os.path.join(work, "roundtrip_from_tga.png")
    run("convert", os.path.join(work, "conv.tga"), "-o", rt_png, "--format", "PNG")
    rt_info = json.loads(run("info", rt_png, "--json"))
    assert rt_info["width"] == 16 and rt_info["height"] == 16

    # Verify pixel-exact straight-alpha preservation under alpha=0 across PNG -> TGA -> PNG
    with open(rt_png, "rb") as f:
        rt_bytes = f.read()
    pos = 8
    idat = bytearray()
    while pos + 8 <= len(rt_bytes):
        clen, ctype = struct.unpack(">I4s", rt_bytes[pos:pos+8])
        cdata = rt_bytes[pos+8:pos+8+clen]
        if ctype == b"IDAT": idat.extend(cdata)
        pos += 12 + clen
    raw_pixels = zlib.decompress(bytes(idat))
    filt, r0, g0, b0, a0 = raw_pixels[0], raw_pixels[1], raw_pixels[2], raw_pixels[3], raw_pixels[4]
    assert (r0, g0, b0, a0) == (200, 100, 50, 0), f"Straight-alpha RGB lost under alpha=0! Got {(r0, g0, b0, a0)} (filter={filt})"
    print("  [PASS] Round-trip PNG -> TGA -> PNG preserved exact straight-alpha RGB under alpha=0 (200,100,50,0)")

    # 6) ArcExtra: WebP lossless decoding via native macOS ImageIO
    webp_in = os.path.join(work, "pixel.webp")
    with open(webp_in, "wb") as f:
        f.write(make_vp8l_1x1(200, 100, 50, 128))
    webp_info = json.loads(run("info", webp_in, "--json"))
    assert webp_info["kind"] == "image" and webp_info["formatTag"] == "WEBP" and webp_info["width"] == 1 and webp_info["height"] == 1, f"Bad WebP info: {webp_info}"
    webp_out = os.path.join(work, "pixel_from_webp.png")
    run("convert", webp_in, "-o", webp_out, "--format", "PNG")
    assert os.path.getsize(webp_out) > 20
    print(f"  [PASS] ArcExtra WebP: decoded via macOS ImageIO ({webp_info['width']}x{webp_info['height']} {webp_info['bpp']}bpp) -> PNG")

    # 7) ArcExtra: RPG Maker MV (.rpgmvp) decryption using System.Text.Json + POSIX path lookup
    rpg_root = os.path.join(work, "rpgmv_game")
    os.makedirs(os.path.join(rpg_root, "data"), exist_ok=True)
    os.makedirs(os.path.join(rpg_root, "img", "pictures"), exist_ok=True)
    rpg_key = bytes.fromhex("0123456789abcdef0011223344556677")
    with open(os.path.join(rpg_root, "data", "System.json"), "w", encoding="utf-8") as f:
        json.dump({"encryptionKey": rpg_key.hex()}, f)
    rpg_header = b"RPGMV\x00\x00\x00\x00\x03\x01\x00\x00\x00\x00\x00"
    enc_png = bytes(a ^ b for a, b in zip(png_bytes[:16], rpg_key)) + png_bytes[16:]
    rpgmvp_in = os.path.join(rpg_root, "img", "pictures", "hero.rpgmvp")
    with open(rpgmvp_in, "wb") as f:
        f.write(rpg_header + enc_png)
    rpg_info = json.loads(run("info", rpgmvp_in, "--json"))
    assert rpg_info["kind"] == "image" and rpg_info["formatTag"] == "RPGMVP" and rpg_info["width"] == 16 and rpg_info["height"] == 16
    rpg_out = os.path.join(work, "hero_dec.png")
    run("convert", rpgmvp_in, "-o", rpg_out, "--format", "PNG")
    assert os.path.getsize(rpg_out) > 20
    print("  [PASS] ArcExtra RPGMVP: System.json key lookup + XOR decryption + PNG conversion verified")

    # 8) ArcExtra: PE32 (.exe) resource archive via pure C# PeResourceReader
    pe_payload = b"GARbro-macOS pure C# PE32 resource payload!\n"
    pe_in = os.path.join(work, "resource_host.exe")
    with open(pe_in, "wb") as f:
        f.write(make_minimal_pe32_with_rcdata(pe_payload))
    pe_list = json.loads(run("list", pe_in, "--json"))
    assert pe_list["format"] == "EXE" and pe_list["count"] == 1, f"Unexpected PE list: {pe_list}"
    pe_out = os.path.join(work, "ext_pe")
    run("extract", pe_in, "-o", pe_out)
    pe_files = [os.path.join(dp, fn) for dp, _, fns in os.walk(pe_out) for fn in fns]
    assert len(pe_files) == 1 and open(pe_files[0], "rb").read() == pe_payload
    print(f"  [PASS] ArcExtra EXE (PE32 .rsrc): pure C# PeResourceReader listed & extracted byte-exact RT_RCDATA")

    # 9) Audio info & XP3 extract with on-the-fly image conversion
    wav_info = json.loads(run("info", wav_in, "--json"))
    assert wav_info["kind"] == "audio" and wav_info["sampleRate"] == 44100 and wav_info["channels"] == 2
    out_conv = os.path.join(work, "ext_xp3_tga")
    run("extract", os.path.join(work, "sample_xp3.xp3"), "-o", out_conv, "--convert-image", "TGA")
    assert any(fn.lower().endswith(".tga") for _, _, fns in os.walk(out_conv) for fn in fns)
    print(f"  [PASS] Audio info ({wav_info['sampleRate']}Hz {wav_info['channels']}ch) & XP3 extract --convert-image TGA")

    # 10) JSON-RPC Server: bidirectional parameters_request, nested archive (XP3->ZIP), previews, creation form, settings, error handling
    nested_src = os.path.join(work, "nested_src")
    os.makedirs(nested_src, exist_ok=True)
    shutil.copy2(os.path.join(work, "sample_zip.zip"), os.path.join(nested_src, "inner.zip"))
    nested_xp3 = os.path.join(work, "nested.xp3")
    run("create", nested_xp3, "--format", "XP3", nested_src)

    proc = subprocess.Popen([*cli_cmd, "--server"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    param_prompts = []
    def rpc_raw(req_id, method, params=None, xp3_choice=None):
        msg = {"id": req_id, "method": method}
        if params is not None:
            msg["params"] = params
        proc.stdin.write(json.dumps(msg) + "\n")
        proc.stdin.flush()
        while True:
            resp = json.loads(proc.stdout.readline())
            if resp.get("type") == "parameters_request":
                param_prompts.append(resp["form"]["formatTag"])
                defaults = {f["key"]: f.get("defaultValue", "") for f in resp["form"].get("fields", [])}
                if xp3_choice and resp["form"]["formatTag"] == "XP3":
                    defaults["scheme"] = xp3_choice
                reply = {"type": "parameters_response", "requestId": resp["requestId"], "accepted": True, "values": defaults}
                proc.stdin.write(json.dumps(reply) + "\n")
                proc.stdin.flush()
                continue
            if resp.get("type") == "progress":
                continue
            return resp

    def rpc(req_id, method, params=None):
        resp = rpc_raw(req_id, method, params)
        assert resp.get("ok") is True, f"RPC {method} failed: {resp}"
        return resp["result"]

    ready = json.loads(proc.stdout.readline())
    assert ready["type"] == "ready" and ready["status"]["schemeLoaded"] is True
    status = ready["status"]
    assert (status["schemeSource"], status["schemeVersion"]) == ("GARbro-Mod", 148), status
    assert status["gameFileCount"] == 1235, status
    assert status["appliedSchemeCount"] == 78, status
    assert status["skippedSchemeTags"] == [], status
    assert status["skippedOptionCount"] == 0, status
    print("  [PASS] Mod database identity, game filename mappings and 100% plugin coverage")

    nav1 = rpc("1", "navigate", {"path": nested_xp3})
    assert nav1["isVirtual"] is True and len(nav1["entries"]) == 1
    assert "XP3" in param_prompts
    nav2 = rpc("2", "enter", {"name": nav1["entries"][0]["name"]})
    assert nav2["isVirtual"] is True and nav2["archiveTag"] == "ZIP"
    rpc("3", "enter", {"name": "script"})
    lst_sc = rpc("4", "list")
    prev_txt = rpc("5", "preview", {"name": lst_sc["entries"][0]["name"], "encoding": "shift-jis"})
    assert "おはよう" in prev_txt["textContent"]
    rpc("6", "go_up")
    rpc("7", "enter", {"name": "cg"})
    lst_cg = rpc("8", "list")
    prev_img = rpc("9", "preview", {"name": lst_cg["entries"][0]["name"]})
    assert prev_img["kind"] == "image" and os.path.exists(prev_img["filePath"]) and prev_img["width"] == 16
    rpc("10", "go_up")
    rpc("11", "enter", {"name": "voice"})
    lst_vo = rpc("12", "list")
    prev_aud = rpc("13", "preview", {"name": lst_vo["entries"][0]["name"]})
    assert prev_aud["kind"] == "audio" and os.path.exists(prev_aud["filePath"]) and prev_aud["sampleRate"] == 44100
    cform = rpc("14", "get_creation_form", {"formatTag": "XP3"})
    assert cform["formatTag"] == "XP3" and len(cform["fields"]) >= 2
    bad_resp = rpc_raw("15", "nonexistent_method")
    assert bad_resp["ok"] is False and bad_resp["errorCode"] == "NotSupportedException"

    # Keep the same server alive across the read-only selection and a create
    # request without an options dictionary. The new archive must be plain.
    param_prompts.clear()
    opened = rpc_raw("16", "navigate", {"path": nested_xp3}, xp3_choice="Ninki Seiyuu [Steam]")
    assert opened["ok"] and "XP3" in param_prompts, opened
    rpc("17", "navigate", {"path": nested_src})
    plain = os.path.join(work, "rpc-default.xp3")
    packed = rpc("18", "create_archive", {"formatTag": "XP3", "inputs": [nested_src], "outputPath": plain})
    assert packed["count"] == 1
    plain_dir = os.path.join(work, "rpc-default")
    run("extract", plain, "-o", plain_dir, "--scheme", "no encryption")
    with open(os.path.join(plain_dir, "inner.zip"), "rb") as actual, open(os.path.join(nested_src, "inner.zip"), "rb") as original:
        assert actual.read() == original.read()
    print("  [PASS] RPC creation without options discards a previous read-only XP3 selection")

    proc.stdin.write(json.dumps({"type": "shutdown"}) + "\n")
    proc.stdin.flush()
    proc.wait(timeout=10)
    print(f"  [PASS] JSON-RPC Server: parameters_request ({param_prompts}), nested XP3->ZIP, CP932/image/audio previews, creation form, clean errors")

    # 11) Zip-Slip path-traversal protection
    evil_zip = os.path.join(work, "evil.zip")
    with zipfile.ZipFile(evil_zip, "w") as zf:
        zf.writestr("../../escaped.txt", b"safe-check")
    evil_out = os.path.join(work, "evil_out")
    run("extract", evil_zip, "-o", evil_out)
    assert not os.path.exists(os.path.join(work, "escaped.txt")), "Path traversal escaped output directory!"
    assert os.path.exists(os.path.join(evil_out, "escaped.txt")), "Sanitized file should reside safely inside output directory"
    print("  [PASS] Zip-Slip path traversal containment verified")

    print("\nEngine checks passed.")
finally:
    shutil.rmtree(work, ignore_errors=True)
PY

if [[ -d "$APP_BUNDLE" ]]; then
    echo ""
    echo "=== 5. Standalone GARbro.app Bundle & Code Signature Verification ==="
    codesign --verify --deep --strict --verbose=1 "$APP_BUNDLE"
    test -f "$APP_BUNDLE/Contents/Resources/LICENSE"
    test -f "$APP_BUNDLE/Contents/Resources/LICENSE-UPSTREAM-MIT"
    test -f "$APP_BUNDLE/Contents/Resources/THIRD_PARTY_NOTICES.md"
    test -f "$APP_BUNDLE/Contents/Resources/AppIcon.icns"
    cmp "$ROOT_DIR/ArcFormats/Resources/Formats.dat" "$APP_BUNDLE/Contents/Resources/engine/GameData/Formats.dat"
    NOTICES="$APP_BUNDLE/Contents/Resources/engine/Licenses"
    test -s "$NOTICES/Upstream-components.txt"
    test -s "$NOTICES/OggVorbisEncoder.txt"
    test -s "$NOTICES"/NVorbis-*-LICENSE
    test -s "$NOTICES"/Microsoft.NETCore.App.Runtime.*-THIRD-PARTY-NOTICES.TXT
    python3 - "$APP_BUNDLE" "$ROOT_DIR" <<'PY'
import os, pathlib, sys
bundle = pathlib.Path(sys.argv[1]) / "Contents"
root = os.fsencode(os.path.realpath(sys.argv[2]) + os.sep)
for file in [bundle / "MacOS/GARbro", *(bundle / "Resources/engine").glob("*")]:
    if file.is_file() and (file.suffix == ".pdb" or root in file.read_bytes()):
        raise SystemExit(f"Build path or debug database in release: {file.name}")
PY
    echo "  [PASS] GARbro.app deep strict codesign and bundled resources verified!"
fi

echo ""
echo "=== 6. File operations, navigation, cancellation and audio ==="
CHECK_DIR="$(mktemp -d)"
trap 'rm -rf "$CHECK_DIR"' EXIT
swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 \
    "$ROOT_DIR"/MacApp/Sources/GARbroApp/{Models,EngineClient}.swift \
    "$ROOT_DIR/Tests/EngineClientChecks.swift" -o "$CHECK_DIR/EngineClientChecks"
"$CHECK_DIR/EngineClientChecks"
swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 \
    "$ROOT_DIR"/MacApp/Sources/GARbroApp/{Models,EngineClient,AppViewModel}.swift \
    "$ROOT_DIR/Tests/PreviewChecks.swift" -o "$CHECK_DIR/PreviewChecks"
"$CHECK_DIR/PreviewChecks"
python3 "$ROOT_DIR/Tests/mod_formats.py" "${CLI_CMD[@]}"
python3 "$ROOT_DIR/Tests/mod_schemes.py" "${CLI_CMD[@]}"
python3 "$ROOT_DIR/Tests/spvm.py" "${CLI_CMD[@]}"
python3 "$ROOT_DIR/Tests/entergram.py" "${CLI_CMD[@]}"
python3 "$ROOT_DIR/Tests/archive_regressions.py" "${CLI_CMD[@]}"
python3 "$ROOT_DIR/Tests/evb.py" "${CLI_CMD[@]}"
python3 "$ROOT_DIR/Tests/settings.py" "${CLI_CMD[@]}"
python3 "$ROOT_DIR/Tests/archive_search.py" "${CLI_CMD[@]}"
python3 "$ROOT_DIR/Tests/compatibility.py" -- "${CLI_CMD[@]}"
python3 "$ROOT_DIR/Tests/cli_args.py" "${CLI_CMD[@]}"
RUNNER=""
if [[ "${#CLI_CMD[@]}" -eq 1 ]]; then
    RUNNER="$CHECK_DIR/NavigationChecks"
    swiftc -parse-as-library -swift-version 5 -target arm64-apple-macosx14.0 \
        "$ROOT_DIR"/MacApp/Sources/GARbroApp/{Models,EngineClient,AppViewModel}.swift \
        "$ROOT_DIR/Tests/NavigationChecks.swift" -o "$RUNNER"
fi
python3 "$ROOT_DIR/Tests/mac_operations.py" "$RUNNER" "${CLI_CMD[@]}"
echo "ALL MACOS REGRESSION TESTS PASSED!"
