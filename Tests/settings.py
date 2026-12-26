# SPDX-License-Identifier: GPL-2.0-only
"""Typed format settings, validation and persistence in an isolated HOME."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile


def settings(*args, valid=True):
    r = subprocess.run([*engine, "settings", *args, "--json"], env=env, cwd=root,
                       capture_output=True, text=True, timeout=30)
    assert (r.returncode == 0) == valid, (args, r.returncode, r.stderr)
    if valid:
        return json.loads(r.stdout)


def read_settings():
    return {s["name"]: s for s in settings()}


if __name__ == "__main__":
    engine = [str(Path(arg).resolve()) if Path(arg).is_file() else arg for arg in sys.argv[1:]]
    with tempfile.TemporaryDirectory(prefix="garbro-settings-") as directory:
        root = Path(directory).resolve()
        env = dict(os.environ, HOME=str(root), TMPDIR=str(root), DOTNET_CLI_HOME=str(root),
                   XDG_CONFIG_HOME=str(root), XDG_CACHE_HOME=str(root), XDG_DATA_HOME=str(root))
        original = read_settings()
        for name in ["ZIPEncodingCP", "NOAEncodingCP", "PFSEncodingCP", "AFAEncodingCP"]:
            assert original[name]["valueType"] == "Encoding" and original[name]["value"].isdigit()
        assert original["JPEGQuality"]["min"] == 1 and original["JPEGQuality"]["max"] == 100
        changes = {"JPEGQuality": "83", "ZIPEncodingCP": "936", "BMPEnableExtensions": "False",
                   "ODNAudioSampleRate": "22050", "TIM2AlphaFormat": "PS2"}
        for key, value in changes.items():
            assert settings("set", key, value)["updated"]
        for key, value in [("JPEGQuality", "0"), ("JPEGQuality", "101"), ("JPEGQuality", ""),
                           ("ZIPEncodingCP", "0"), ("ZIPEncodingCP", "123456"),
                           ("ODNAudioSampleRate", "10000"), ("TIM2AlphaFormat", "bad"), ("BMPEnableExtensions", "maybe")]:
            settings("set", key, value, valid=False)

        # Each CLI invocation is a fresh process. Only explicitly changed fields should survive.
        restored = read_settings()
        for key, before in original.items():
            assert restored[key]["value"] == changes.get(key, before["value"]), key
        config = root / "Library/Application Support/GARbro/FormatSettings.json"
        assert json.loads(config.read_text()) == changes
        config.write_text(json.dumps({**changes, "JPEGQuality": "999"}))
        recovered = read_settings()
        assert recovered["JPEGQuality"] == original["JPEGQuality"]
        assert recovered["ZIPEncodingCP"] == restored["ZIPEncodingCP"]
        config.write_text("{")
        assert read_settings() == original
        settings("set", "JPEGQuality", "85", valid=False)
        assert config.read_text() == "{"
    print("  [PASS] Format settings validation, isolated persistence and recovery")
