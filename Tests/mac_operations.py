# SPDX-License-Identifier: GPL-2.0-only
"""Integration checks for the Mac engine and the Swift app's navigation model."""
import io
import json
import math
import os
from pathlib import Path
import signal
import struct
import subprocess
import sys
import tempfile
import warnings
import wave
import zipfile


def cli(*args, success=True, **kwargs):
    result = subprocess.run([*engine, *args], capture_output=True, text=True, timeout=45, **kwargs)
    assert (result.returncode == 0) == success, (args, result.returncode, result.stdout, result.stderr)
    return result.stdout


def archive(path, entries):
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        for name, data in entries.items():
            z.writestr(name, data)


def check_navigation(root, runner):
    (root / "A/B").mkdir(parents=True)
    (root / "A/C").mkdir()
    nested = io.BytesIO()
    archive(nested, {"inside.txt": "inner"})
    archive(root / "A/box.zip", {"images/inner.zip": nested.getvalue(), "images/a.txt": "outer"})
    archive("browser.zip", {"line.ks": "abc", "LINE2.KS": "def", "sub/hidden.ks": "nested",
                            "hello.wav": "not audio", "plain": "text", "data.bin": b"\x00" * 32})
    archive("dialog.zip", {"dialog.ks": "a" * 8192})
    Path("book.txt").write_text("plain text")
    archive("boundary.zip", {"boundary.ks": "a" * (512 * 1024 - 1) + "音楽"})
    with warnings.catch_warnings(), zipfile.ZipFile("duplicates.zip", "w") as z:
        warnings.filterwarnings("ignore", message="Duplicate name:")
        for name, text in [("A.txt", "upper"), ("a.txt", "lower"), ("same.ks", "first"),
                           ("same.ks", "second"), ("é.md", "NFC"), ("e\u0301.md", "NFD")]:
            z.writestr(name, text)
    if runner:
        archive("rows.zip", {f"row-{i:04d}.txt": str(i) for i in range(2048)})
        subprocess.run([runner, root], check=True, timeout=60, env=dict(os.environ, GARBRO_ENGINE_PATH=engine[0]))


def check_files(root):
    Path("packs").mkdir()
    source = "packs/demo.zip"
    archive(source, {"a/same.txt": "one", "b/same.txt": "two", "b/last.txt": "three"})
    assert json.loads(cli("list", source, "--json"))["archive"] == str(root / source)
    def extract(dest, *args):
        return json.loads(cli("extract", source, "-o", dest, *args, "--json"))
    assert extract("none", "--filter", "*.ogg")["extracted"] == 0
    assert not list(Path("none").rglob("*"))
    assert extract("requested", "--filter", "*last.txt")["extracted"] == 1
    assert Path("requested/b/last.txt").read_text() == "three"
    assert not Path("packs/requested").exists()
    assert extract("flat", "--flat", "--overwrite")["extracted"] == 3
    assert sorted(p.read_text() for p in Path("flat").iterdir()) == ["one", "three", "two"]
    Path("flat/same.txt").write_text("old")
    assert extract("flat", "--flat")["skipped"] == 3
    assert Path("flat/same.txt").read_text() == "old"
    cli("extract", source, "-o", "bad-target", "--convert-audio", "UNKNOWN", success=False)
    archive("broken.zip", {"bad.png": b"invalid"})
    cli("extract", "broken.zip", "-o", "broken", "--convert-image", "TIFF", success=False)
    assert not list(Path("broken").rglob("*"))
    old = Path(source).read_bytes()
    cli("create", source, "--format", "ZIP", source, success=False)
    cli("create", source, "--format", "ZIP", "book.txt", "missing.txt", success=False)
    assert Path(source).read_bytes() == old
    for name in ("first", "second"):
        Path(name).mkdir()
        Path(name, "book.txt").write_text(name)
    Path("first/.hidden").mkdir()
    Path("first/.hidden/private").write_text("private")
    for _ in range(2):
        cli("create", "first/out.zip", "--format", "ZIP", "first")
        with zipfile.ZipFile("first/out.zip") as z:
            assert z.namelist() == ["book.txt"], z.namelist()
    cli("create", "both.zip", "--format", "ZIP", "first/book.txt", "second")
    with zipfile.ZipFile("both.zip") as z:
        assert {s.replace("\\", "/"): z.read(s) for s in z.namelist()} == {
            "first/book.txt": b"first", "second/book.txt": b"second"}
    print("  [PASS] CLI paths, filter scope, collisions, failed conversion and archive replacement")


def check_collisions():
    for name, expected in [("a.txt", ["lower"]), ("A.txt", ["upper"]), ("same.ks", ["first", "second"])]:
        dest = Path("entry-" + expected[0])
        cli("extract", "duplicates.zip", "--entry", name, "-o", dest)
        assert sorted(f.read_text() for f in dest.iterdir()) == expected
    cli("extract", "duplicates.zip", "--filter=*.txt", "-o", "by-case", "--overwrite")
    assert sorted(f.read_text() for f in Path("by-case").iterdir()) == ["lower", "upper"]
    cli("extract", "duplicates.zip", "--filter=*.md", "-o", "by-form", "--overwrite")
    assert sorted(f.read_text() for f in Path("by-form").iterdir()) == ["NFC", "NFD"]

    archive("case-dir.zip", {"Upper/File.txt": "A", "upper/file.txt": "b", "Solo/X.txt": "one"})
    for i, (name, expected) in enumerate([("Upper", "A"), ("upper", "b"), ("solo", "one")]):
        dest = Path(f"case-dir-{i}")
        result = json.loads(cli("extract", "case-dir.zip", "--entry", name, "-o", dest, "--json"))
        assert result["extracted"] == 1 and [f.read_text() for f in dest.rglob("*.txt")] == [expected]
    for folder in ("left", "right"):
        source = Path("tree", folder)
        source.mkdir(parents=True)
        (source / "shared.txt").write_text(folder)
    target = Path("collision.xp3")
    target.write_bytes(b"existing")
    cli("create", target, "--format", "XP3", "tree", "--option", "retainStructure=false", success=False)
    assert target.read_bytes() == b"existing"
    cli("create", target, "--format", "XP3", "tree", "--option", "retainStructure=true")
    cli("extract", target, "-o", "retained")
    assert sorted(f.read_text() for f in Path("retained").rglob("shared.txt")) == ["left", "right"]
    print("  [PASS] Case variants, Unicode equivalence, duplicate paths and XP3 name collisions")


def check_audio():
    with wave.open("tone.wav", "wb") as wav:
        wav.setparams((1, 2, 44100, 0, "NONE", ""))
        wav.writeframes(b"".join(struct.pack("<h", int(12000 * math.sin(i * 0.06))) for i in range(16000)))
    archive("audio.zip", {"tone.wav": Path("tone.wav").read_bytes()})
    result = json.loads(cli("extract", "audio.zip", "-o", "music", "--convert-audio", "OGG", "--json"))
    assert result["converted"] == 1 and result["failed"] == 0, result
    assert Path("music/tone.ogg").read_bytes()[:4] == b"OggS"
    cli("convert", "music/tone.ogg", "-o", "back.wav", "--format", "WAV")
    # The Vorbis reader outputs IEEE-float WAV (tag 3), unsupported by Python 3.9 wave.
    data = Path("back.wav").read_bytes()
    assert data[:4] == b"RIFF" and data[8:16] == b"WAVEfmt " and data[36:40] == b"data"
    assert struct.unpack_from("<HHI", data, 20) == (3, 1, 44100)
    assert struct.unpack_from("<I", data, 40)[0] == len(data) - 44 == 16000 * 4
    samples = struct.unpack_from("<16000f", data, 44)
    assert all(math.isfinite(x) for x in samples) and 0.2 < max(samples) < 0.6
    print("  [PASS] ZIP → Ogg Vorbis → IEEE-float WAV, 16000 samples")
    # Two different source extensions with the same stem must not overwrite each other.
    archive("mixed.zip", {"tone.wav": Path("tone.wav").read_bytes(),
                          "tone.ogg": Path("music/tone.ogg").read_bytes()})
    result = json.loads(cli("extract", "mixed.zip", "-o", "mixed", "--convert-audio", "WAV", "--json"))
    assert result["converted"] == 2 and len(list(Path("mixed").glob("*.wav"))) == 2
    with wave.open("short.wav", "wb") as wav:
        wav.setparams((2, 2, 44100, 0, "NONE", ""))
        wav.writeframes(struct.pack("<hh", 2000, -2000) * 512)
    cli("convert", "short.wav", "-o", "short.ogg")
    cli("convert", "short.ogg", "-o", "stereo.wav")
    assert Path("stereo.wav").stat().st_size == 44 + 512 * 2 * 4
    ffmpeg = os.environ.get("GARBRO_FFMPEG") or next(
        (p for p in ["/opt/homebrew/bin/ffmpeg", "/usr/local/bin/ffmpeg"] if Path(p).is_file()), None)
    if ffmpeg:
        decoded = subprocess.check_output([ffmpeg, "-v", "error", "-i", "music/tone.ogg", "-f", "f32le", "-"],
                                          timeout=20)
        assert len(decoded) == 16000 * 4
        subprocess.run([ffmpeg, "-v", "error", "-i", "tone.wav", "-c:a", "wmav2", "tone.wma"],
                       check=True, timeout=20)
        cli("convert", "tone.wma", "-o", "wma.wav")
        with wave.open("wma.wav", "rb") as wav:
            assert wav.getframerate() == 44100 and wav.getnframes() > 10000
        cli("convert", "tone.wma", "-o", "missing.wav", success=False,
            env=dict(os.environ, GARBRO_FFMPEG="/nonexistent/ffmpeg"))
        assert not Path("missing.wav").exists()
        print("  [PASS] Optional WMA decoder and missing-FFmpeg behavior")


def check_rpc(root):
    Path("large").mkdir()
    for i in range(40):
        Path("large", str(i)).write_bytes(os.urandom(128 * 1024))
    target = root / "existing.zip"
    target.write_bytes(b"original archive")
    with subprocess.Popen([*engine, "--server"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as proc:
        def send(**request):
            proc.stdin.write(json.dumps(request) + "\n")
            proc.stdin.flush()

        def call(method, cancel=False, **params):
            send(id=method, type="request", method=method, params=params)
            while True:
                msg = json.loads(proc.stdout.readline())
                if msg["type"] == "response":
                    return msg
                assert msg["type"] == "progress", msg
                if cancel:
                    send(id=method, type="cancel")
                    cancel = False

        def timed_out(*_):
            proc.kill()
            raise TimeoutError("Timed out waiting for RPC")
        signal.signal(signal.SIGALRM, timed_out)
        signal.alarm(45)
        try:
            assert json.loads(proc.stdout.readline())["type"] == "ready"
            for folder, filename in [("Upper", "Upper/File.txt"), ("upper", "upper/file.txt")]:
                rows = call("navigate", path=str(root / "case-dir.zip"))["result"]["entries"]
                assert {e["name"] for e in rows if e["isDirectory"]} == {"Upper", "upper", "Solo"}
                nested = call("enter", name=folder)["result"]
                assert [e["name"] for e in nested["entries"]] == [filename], nested
            items = call("navigate", path=str(root / "duplicates.zip"))["result"]
            keys = [e["selectionKey"] for e in items["entries"] if e["name"] == "same.ks"]
            assert len(set(keys)) == 2
            assert [call("preview", name=k)["result"]["textContent"] for k in keys] == ["first", "second"]
            archive(root / "replacement.zip", {"changed.txt": "new"})
            os.replace(root / "replacement.zip", root / "duplicates.zip")
            new = call("refresh")["result"]
            assert new["sessionId"] != items["sessionId"]
            assert [e["name"] for e in new["entries"]] == ["changed.txt"]
            assert not call("preview", name=keys[1])["ok"]
            print("  [PASS] RPC refresh reopens a replaced archive and rejects old row keys")
            call("navigate", path=str(root / "boundary.zip"))
            preview = call("preview", name="boundary.ks")["result"]
            assert preview["truncated"] and preview["textContent"] == "a" * (512 * 1024 - 1)
            first = call("navigate", path=str(root / "dialog.zip"))["result"]
            second = call("navigate", path=str(root / "packs/demo.zip"))["result"]
            out = str(root / "stale")
            assert not call("extract", outputDirectory=out, sessionId=first["sessionId"])["ok"]
            assert not call("extract", outputDirectory=out)["ok"]
            assert not call("extract", outputDirectory=out, sessionId=second["sessionId"], entries="bad")["ok"]
            assert call("extract", outputDirectory=out, sessionId=second["sessionId"],
                        entries=[])["result"]["extracted"] == 0
            physical = call("navigate", path=str(root))["result"]
            assert not call("extract", outputDirectory=out, sessionId=physical["sessionId"])["ok"]
            assert not Path(out).exists()
            answer = call("create_archive", cancel=True, formatTag="ZIP", outputPath=str(target),
                          inputs=[str(root / "large")])
            assert not answer["ok"] and answer["errorCode"] == "canceled", answer
            assert target.read_bytes() == b"original archive" and not list(root.glob(".garbro-*.tmp"))
            print("  [PASS] RPC stale/empty selections, physical directory guard and canceled repack")
        finally:
            if proc.poll() is None:
                send(type="shutdown")
                proc.wait(timeout=10)
            signal.alarm(0)


if __name__ == "__main__":
    runner, *engine = sys.argv[1:]
    with tempfile.TemporaryDirectory(prefix="garbro-tests-") as folder:
        root = Path(folder).resolve()
        os.chdir(root)
        check_navigation(root, runner)
        check_files(root)
        check_collisions()
        check_audio()
        check_rpc(root)
