# SPDX-License-Identifier: GPL-2.0-only
"""Run with python3 Tests/cli_args.py <garbro-cli | dotnet garbro-cli.dll>."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import wave
import zipfile


def cli(*args, expected=0):
    result = subprocess.run([*engine, *args], cwd=root, stdin=subprocess.DEVNULL,
                            capture_output=True, text=True, timeout=30)
    assert result.returncode == expected, (args, result.returncode, result.stdout, result.stderr)
    if expected:
        assert result.stderr.strip(), args
    return result.stdout


def check_selection():
    archive = root / "sample.zip"
    with zipfile.ZipFile(archive, "w") as z:
        z.writestr("one.txt", b"one")
        z.writestr("two=2.ks", b"two")
        z.writestr("--overwrite", b"three")
    original = archive.read_bytes()

    for flags in [
        ["--filer=*.ks"], ["--entries", "one.txt"], ["--filter"], ["--filter", "--json"],
        ["--filter="], ["--entry", "--server"], ["--entry", " "], ["--entry", "--overwrite"], ["--filter=*", "--entry=one.txt"],
        ["--filter=*", "--filter=*.txt"], ["--overwrite", "--no-overwrite"], ["--overwrite=false"],
        ["--option=malformed"], ["--option", " =bad"], ["--output=elsewhere"], ["unexpected.txt"],
        ["--convert-image", "--flat"], ["--format=ZIP"],
    ]:
        cli("extract", archive, "-o", "unexpected", *flags, expected=2)
    cli("extract", archive, "-o", "--filter=*.ks", expected=2)
    cli("settings", "set", "missing-value", expected=2)
    cli("status", "unexpected", expected=2)
    cli("formats", "--type", "--writable", expected=2)
    cli("pack", "unexpected.zip", "-f", "ZIP", archive, "--unknown", expected=2)
    cli("convert", archive, "-o", "bad.wav", "-f", "WAV", "--format=OGG", expected=2)
    cli("create", "bad.zip", "-f", "ZIP", archive, "--option=x=1", "--option", "X=2", expected=2)
    assert list(root.iterdir()) == [archive] and archive.read_bytes() == original

    result = json.loads(cli("x", "--output=selected", archive, "--filter=*.ks", "--json"))
    selected = root / "selected"
    assert result["extracted"] == 1 and list(selected.iterdir()) == [selected / "two=2.ks"]
    assert (selected / "two=2.ks").read_bytes() == b"two"

    (selected / "--overwrite").write_bytes(b"keep")
    result = json.loads(cli("extract", archive, "-o", selected, "--entry=--overwrite",
                            "--entry", "one.txt", "--json"))
    assert result["extracted"] == result["skipped"] == 1
    assert (selected / "--overwrite").read_bytes() == b"keep"
    assert (selected / "one.txt").read_bytes() == b"one"
    cli("pack", "-f=ZIP", "--", "-packed.zip", "selected/one.txt")
    assert json.loads(cli("ls", "--json", "--", "-packed.zip"))["count"] == 1


def check_info():
    for codec, encoding in [("utf-8", "utf-8"), ("cp932", "shift-jis")]:
        script = root / "script.txt"
        script.write_bytes("音楽と空".encode(codec))
        result = json.loads(cli("info", script, "--json"))
        assert result["encoding"] == encoding and result["textContent"] == "音楽と空", result

    sound = root / "silence.wav"
    with wave.open(str(sound), "wb") as out:
        out.setparams((1, 2, 8000, 0, "NONE", ""))
        out.writeframes(bytes(1600))
    result = json.loads(cli("info", "--json", sound))
    assert result["sampleRate"] == 8000 and "filePath" not in result, result


if __name__ == "__main__":
    engine = [str(Path(arg).resolve()) if Path(arg).is_file() else arg for arg in sys.argv[1:]]
    with tempfile.TemporaryDirectory(prefix="garbro-cli-") as directory:
        root = Path(directory).resolve()
        check_selection()
        check_info()
    print("  [PASS] CLI selection, option validation, text encoding and preview metadata")
