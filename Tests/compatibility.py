# SPDX-License-Identifier: GPL-2.0-only
"""Inventory loaded handlers and compare raw exports against independent reference trees."""
import argparse
from collections import Counter
from hashlib import sha256
import json
from pathlib import Path
import struct
import subprocess
import tempfile
import unicodedata
import zipfile


def manifest(root):
    """Match APFS and Windows spellings, but preserve case and reject ambiguous paths."""
    files = {}
    if not root.is_dir() or root.is_symlink():
        raise ValueError("Expected a reference directory.")
    for item in root.rglob("*"):
        if item.is_symlink():
            raise ValueError("Reference/output tree contains a symbolic link.")
        if item.is_dir():
            continue
        if not item.is_file():
            raise ValueError("Expected a regular file.")
        key = unicodedata.normalize("NFC", item.relative_to(root).as_posix())
        if key in files:
            raise ValueError("Duplicate normalized path in tree.")
        digest = sha256()
        with item.open("rb") as stream:
            for block in iter(lambda: stream.read(1024 * 1024), b""):
                digest.update(block)
        files[key] = (item.stat().st_size, digest.hexdigest())
    if not files:
        raise ValueError("No files to compare.")
    return files


def diff(expected, actual):
    return {
        "missing": sorted(expected.keys() - actual.keys()),
        "extra": sorted(actual.keys() - expected.keys()),
        "changed": sorted(k for k in actual.keys() & expected.keys() if actual[k] != expected[k]),
    }


def make_fixtures(root):
    # Independent writers: neither calls the GARbro code under test.
    entries = {"scripts/start.ks": b"line\r\n", "data/voice.bin": bytes(range(256)) * 73,
               "data/字幕.txt": "テスト".encode("cp932")}
    reference = root / "reference"
    for name, body in entries.items():
        path = reference / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(body)
    with zipfile.ZipFile(root / "test.zip", "w") as z:
        for i, (name, body) in enumerate(entries.items()):
            z.writestr(name, body, compress_type=zipfile.ZIP_DEFLATED if i else zipfile.ZIP_STORED)
    index, data = bytearray(), bytearray()
    for name, body in entries.items():
        index += name.encode("cp932") + b"\0" + struct.pack(">II", len(data), len(body))
        data += body
    (root / "test.sar").write_bytes(struct.pack(">HI", len(entries), 6 + len(index)) + index + data)
    return reference


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--report", type=Path, help="Write a new JSON inventory without source paths")
    parser.add_argument("--compare", nargs=2, type=Path, action="append", default=[],
                        metavar=("ARCHIVE", "REFERENCE"), help="Compare with an untouched raw GARbro export")
    parser.add_argument("engine", nargs="+", help="Use -- followed by the command to run garbro-cli")
    args = parser.parse_args()

    def run(*params):
        result = subprocess.run([*args.engine, *params, "--json"], check=True, capture_output=True, timeout=300)
        return json.loads(result.stdout)

    handlers = run("formats")
    report = [{"type": f["type"], "tag": f["tag"], "implementation": f["implementation"],
               "evidence": "registered"} for f in handlers]
    checks = []

    def compare(archive, reference, expected_tag=None, level="reference-matched"):
        listing = run("list", archive)
        tag = listing["format"]
        if expected_tag and expected_tag != tag:
            raise AssertionError(f"Expected {expected_tag}, got {tag}")
        baseline = manifest(reference)
        with tempfile.TemporaryDirectory() as work:
            summary = run("extract", archive, "--output", work)
            if (summary["failed"] or summary["skipped"] or summary["extracted"] != len(baseline)
                    or listing["count"] != len(baseline)):
                raise AssertionError(f"{tag}: incomplete extraction or file count mismatch")
            delta = diff(baseline, manifest(Path(work)))
            if any(delta.values()):
                raise AssertionError(f"{tag}: raw output differs: {delta}")
        candidates = [r for r in report if r["type"] == "archive" and r["tag"] == tag]
        # A tag shared by different implementations cannot identify which one ran.
        if len(candidates) == 1:
            candidates[0]["evidence"] = level
        checks.append({"format": tag, "files": len(baseline), "evidence": level, "handlersWithTag": len(candidates)})

    if diff({"a": "1", "b": "2"}, {"b": "3", "c": "1"}) != {
            "missing": ["a"], "extra": ["c"], "changed": ["b"]}:
        raise AssertionError("Differential check did not detect a mismatch")
    with tempfile.TemporaryDirectory() as work:
        root = Path(work)
        reference = make_fixtures(root)
        for tag in ["ZIP", "SAR"]:
            compare(root / ("test." + tag.lower()), reference, tag, "synthetic")

        # Record self round-trips separately from independently encoded fixtures.
        flat = root / "flat"
        flat.mkdir()
        (flat / "scene.txt").write_bytes(b"hello" * 144)
        (flat / "data.bin").write_bytes(bytes(range(256)))
        for tag, extension in [("XP3", "xp3"), ("RPA", "rpa"), ("NSA", "nsa"),
                               ("PAK/LAC", "pak"), ("PAK/KCAP", "pak")]:
            archive = root / (tag.split("/")[-1] + "." + extension)
            subprocess.run([*args.engine, "create", archive, "--format", tag, flat],
                           check=True, capture_output=True, timeout=60)
            compare(archive, flat, tag, "round-trip")

    for archive, reference in args.compare:
        if not archive.is_file():
            parser.error("Comparison requires an archive file.")
        compare(archive.resolve(), reference)
    totals = dict(Counter(r["evidence"] for r in report))
    if args.report:
        with args.report.open("x", encoding="utf-8") as output:
            json.dump({"schema": 1, "totals": totals, "checks": checks, "handlers": report}, output,
                      indent=2, ensure_ascii=False)
            output.write("\n")
    print(f"  [PASS] {len(handlers)} registered handlers, {len(checks)} raw output comparisons: {totals}")


if __name__ == "__main__":
    main()
