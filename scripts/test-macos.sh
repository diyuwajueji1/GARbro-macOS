#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET_BIN="${DOTNET_BIN:-$ROOT_DIR/.dotnet/dotnet}"
if [[ ! -x "$DOTNET_BIN" ]]; then
    DOTNET_BIN="$(command -v dotnet)"
fi

CLI_BIN="$ROOT_DIR/dist/engine/garbro-cli"
if [[ -x "$CLI_BIN" ]]; then
    CLI_CMD=("$CLI_BIN")
else
    CLI_CMD=("$DOTNET_BIN" "$ROOT_DIR/MacEngine/bin/Release/net10.0/garbro-cli.dll")
fi

echo "=== 1. Engine Status & Formats.dat Scheme DB ==="
"${CLI_CMD[@]}" status

echo ""
echo "=== 2. Verify Formats.dat Populated Known Game Schemes ==="
for tag in XP3 INT YPF NPA PACK/QLIE WAR; do
    count=$("${CLI_CMD[@]}" params "$tag" | grep -c '"label"' || true)
    printf "  %-6s : %d option/field entries\n" "$tag" "$count"
done

echo ""
echo "=== 3. Writable Archive Formats ==="
"${CLI_CMD[@]}" formats --type archive --writable

echo ""
echo "=== 4. Automated End-to-End Archive, Image, Audio, Shift-JIS, Security & RPC Tests ==="
python3 - "${CLI_CMD[@]}" <<'PY'
import json, math, os, shutil, struct, subprocess, sys, tempfile, wave, zlib

cli_cmd = sys.argv[1:]
work = tempfile.mkdtemp(prefix="garbro-macos-test-")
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

    def png_chunk(ctype, data):
        return struct.pack(">I", len(data)) + ctype + data + struct.pack(">I", zlib.crc32(ctype + data) & 0xFFFFFFFF)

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

    def run(*args):
        r = subprocess.run([*cli_cmd, *args], capture_output=True, text=True)
        if r.returncode != 0:
            raise RuntimeError(f"CLI failed {args}:\nSTDOUT:\n{r.stdout}\nSTDERR:\n{r.stderr}")
        return r.stdout

    # Test create -> list -> extract -> byte-exact verification across XP3, ZIP, RPA, NSA
    for fmt, ext in [("XP3", ".xp3"), ("ZIP", ".zip"), ("RPA", ".rpa"), ("NSA", ".nsa")]:
        arc = os.path.join(work, f"sample_{fmt.lower()}{ext}")
        extra = ["--option", "retainStructure=true"] if fmt == "XP3" else []
        run("create", arc, "--format", fmt, src, *extra)
        lst = json.loads(run("list", arc, "--json"))
        arc_fmt = lst["format"]
        cnt = lst["count"]
        print(f"  [PASS] {fmt}: created {os.path.getsize(arc)} bytes, recognized={arc_fmt}, entries={cnt}")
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
        print(f"  [PASS] {fmt}: byte-exact extraction verified (PNG + WAV + Shift-JIS filename/script)")

    # Test Image conversions: PNG -> TGA, BMP, TIFF, JPEG, and TGA -> PNG round-trip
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
    print("  [PASS] Round-trip PNG -> TGA -> PNG verified 16x16")

    # Test Audio info + WAV conversion
    wav_info = json.loads(run("info", wav_in, "--json"))
    assert wav_info["kind"] == "audio" and wav_info["sampleRate"] == 44100 and wav_info["channels"] == 2
    print(f"  [PASS] Audio info: {wav_info['sampleRate']}Hz {wav_info['channels']}ch {wav_info['durationSeconds']:.2f}s")

    # Test Extraction with on-the-fly image conversion (XP3 -> TGA)
    out_conv = os.path.join(work, "ext_xp3_tga")
    run("extract", os.path.join(work, "sample_xp3.xp3"), "-o", out_conv, "--convert-image", "TGA")
    tga_found = any(fn.lower().endswith(".tga") for _, _, fns in os.walk(out_conv) for fn in fns)
    assert tga_found, "Expected converted .tga file from XP3 extract --convert-image TGA"
    print("  [PASS] XP3 extract with --convert-image TGA")

    # Test Nested Archive (ZIP inside XP3) via JSON-RPC --server + CP932 preview + Image preview + Audio preview
    nested_src = os.path.join(work, "nested_src")
    os.makedirs(nested_src, exist_ok=True)
    shutil.copy2(os.path.join(work, "sample_zip.zip"), os.path.join(nested_src, "inner.zip"))
    nested_xp3 = os.path.join(work, "nested.xp3")
    run("create", nested_xp3, "--format", "XP3", nested_src)

    proc = subprocess.Popen([*cli_cmd, "--server"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    param_prompts = []
    def rpc(req_id, method, params=None):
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
                reply = {"type": "parameters_response", "requestId": resp["requestId"], "accepted": True, "values": defaults}
                proc.stdin.write(json.dumps(reply) + "\n")
                proc.stdin.flush()
                continue
            if resp.get("type") == "progress":
                continue
            assert resp.get("ok") is True, f"RPC {method} failed: {resp}"
            return resp["result"]

    ready = json.loads(proc.stdout.readline())
    assert ready["type"] == "ready" and ready["status"]["schemeLoaded"] is True

    nav1 = rpc("1", "navigate", {"path": nested_xp3})
    assert nav1["isVirtual"] is True and len(nav1["entries"]) == 1
    assert "XP3" in param_prompts, "Expected interactive parameters_request for XP3"
    # Step into inner.zip inside nested.xp3!
    nav2 = rpc("2", "enter", {"name": nav1["entries"][0]["name"]})
    assert nav2["isVirtual"] is True and nav2["archiveTag"] == "ZIP"
    # Step into script/ inside inner.zip and preview CP932 script
    rpc("3", "enter", {"name": "script"})
    lst_sc = rpc("4", "list")
    prev_txt = rpc("5", "preview", {"name": lst_sc["entries"][0]["name"], "encoding": "shift-jis"})
    assert "おはよう" in prev_txt["textContent"]
    # Go up -> enter cg -> preview image via temp file path (zero base64!)
    rpc("6", "go_up")
    rpc("7", "enter", {"name": "cg"})
    lst_cg = rpc("8", "list")
    prev_img = rpc("9", "preview", {"name": lst_cg["entries"][0]["name"]})
    assert prev_img["kind"] == "image" and os.path.exists(prev_img["filePath"]) and prev_img["width"] == 16
    # Go up -> enter voice -> preview audio via temp wav file path
    rpc("10", "go_up")
    rpc("11", "enter", {"name": "voice"})
    lst_vo = rpc("12", "list")
    prev_aud = rpc("13", "preview", {"name": lst_vo["entries"][0]["name"]})
    assert prev_aud["kind"] == "audio" and os.path.exists(prev_aud["filePath"]) and prev_aud["sampleRate"] == 44100

    proc.stdin.write(json.dumps({"type": "shutdown"}) + "\n")
    proc.stdin.flush()
    proc.wait(timeout=10)
    print(f"  [PASS] JSON-RPC Server: bidirectional parameters_request ({param_prompts}), nested archive (XP3 -> ZIP), CP932 text, temp-file image & audio preview!")

    # Verify pixel-exact straight-alpha preservation across PNG -> TGA -> PNG!
    with open(rt_png, "rb") as f:
        rt_bytes = f.read()
    # Parse IDAT from roundtrip PNG and check pixel (0,0) has R=200, G=100, B=50, A=0
    pos = 8
    idat = bytearray()
    while pos + 8 <= len(rt_bytes):
        clen, ctype = struct.unpack(">I4s", rt_bytes[pos:pos+8])
        cdata = rt_bytes[pos+8:pos+8+clen]
        if ctype == b"IDAT": idat.extend(cdata)
        pos += 12 + clen
    raw_pixels = zlib.decompress(bytes(idat))
    # First row filter byte + first pixel (RGBA)
    filt, r0, g0, b0, a0 = raw_pixels[0], raw_pixels[1], raw_pixels[2], raw_pixels[3], raw_pixels[4]
    assert (r0, g0, b0, a0) == (200, 100, 50, 0), f"Straight-alpha RGB lost under alpha=0! Got {(r0, g0, b0, a0)} (filter={filt})"
    print("  [PASS] Pixel-exact straight-alpha RGB under alpha=0 preserved (200,100,50,0) across PNG -> TGA -> PNG!")

    # Test Zip Slip path-traversal protection
    import zipfile
    evil_zip = os.path.join(work, "evil.zip")
    with zipfile.ZipFile(evil_zip, "w") as zf:
        zf.writestr("../../escaped.txt", b"safe-check")
    evil_out = os.path.join(work, "evil_out")
    run("extract", evil_zip, "-o", evil_out)
    assert not os.path.exists(os.path.join(work, "escaped.txt")), "Path traversal escaped output directory!"
    assert os.path.exists(os.path.join(evil_out, "escaped.txt")), "Sanitized file should reside safely inside output directory"
    print("  [PASS] Zip-Slip path traversal containment verified!")

    print("\nALL STAGE 1 TESTS PASSED!")
finally:
    shutil.rmtree(work, ignore_errors=True)
PY
