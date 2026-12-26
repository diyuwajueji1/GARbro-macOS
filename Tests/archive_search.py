# SPDX-License-Identifier: GPL-2.0-only
"""Black-box CLI and stdio MCP checks using only local synthetic archives."""
from contextlib import contextmanager
from hashlib import sha256
import json
import os
from pathlib import Path
import select
import subprocess
import sys
import tempfile
import zipfile

engine = sys.argv[1:]


def search(*options, ok=True):
    p = subprocess.run([*engine, "search", *options, "--json"], capture_output=True, timeout=30)
    assert (p.returncode == 0) == ok, (options, p.returncode, p.stderr)
    return json.loads(p.stdout) if ok else None


class Client:
    def __init__(self, proc):
        self.proc = proc
        self.seq = 0
        self.notifications = []

    def send(self, message):
        data = json.dumps({"jsonrpc": "2.0", **message}) + "\n"
        self.proc.stdin.write(data.encode())
        self.proc.stdin.flush()

    def request(self, method, params=None, error=None):
        self.seq += 1
        self.send({"id": self.seq, "method": method, "params": params or {}})
        while True:
            assert select.select([self.proc.stdout], [], [], 15)[0], method
            raw = self.proc.stdout.readline()
            assert raw, (method, self.proc.poll())
            response = json.loads(raw)
            if "method" in response:
                self.notifications.append(response)
                continue
            assert response["jsonrpc"] == "2.0" and response["id"] == self.seq, response
            if error is not None:
                assert response["error"]["code"] == error, response
                return response["error"]
            assert "result" in response, response
            return response["result"]

    def call(self, tool, ok=True, progress=False, **args):
        params = {"name": "garbro_" + tool, "arguments": args}
        if progress:
            params["_meta"] = {"progressToken": "scan-1"}
        result = self.request("tools/call", params)
        assert result["isError"] is not ok, result
        if ok:
            assert json.loads(result["content"][0]["text"]) == result["structuredContent"]
            return result["structuredContent"]


@contextmanager
def connect(root, output=None):
    args = [*engine, "--mcp", "--root", root]
    if output:
        args += ["--output", output]
    with subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE, bufsize=0) as p:
        try:
            yield Client(p)
        finally:
            p.stdin.close()
            try:
                assert p.wait(timeout=5) == 0
            except subprocess.TimeoutExpired:
                p.kill()
                raise


def main(tmp):
    root, out = tmp / "games", tmp / "out"
    nested = root / "sub"
    nested.mkdir(parents=True)
    out.mkdir()
    contents = b"test script"
    with zipfile.ZipFile(root / "a.zip", "w", compression=zipfile.ZIP_DEFLATED) as z:
        z.writestr("scripts/台詞.ks", contents)
        z.writestr("assets/VOICE.ogg", b"voice")
        z.writestr("name.txt", b"first")
        for i in range(45):
            z.writestr(f"assets/file{i}.png", b"image")
    with zipfile.ZipFile(nested / "b.zip", "w") as z:
        z.writestr("name.txt", b"second")
        z.writestr("sub/test.ks", b"file")
    (root / "broken.zip").write_bytes(b"bad")
    (root / "loop").symlink_to(root)
    (root / "alias.zip").symlink_to(root / "a.zip")
    (root / "outside").symlink_to(out)
    assert search(root, "--query", "*.ks", "--mode", "glob")["opened"] == 2
    result = search(root, "--query", "**/*.ks", "--mode", "glob")
    assert [h["archive"] for h in result["matches"]] == ["a.zip", "sub/b.zip"], result
    assert result["skipped"] == 1 and result["examined"] == 3 and not result["truncated"]
    assert len(search(root, "--query", r"/(台詞|test)\.ks$", "--mode", "regex")["matches"]) == 2
    assert len(search(root, "--type", "image")["matches"]) == 45
    assert search(root, "--query", "voice")["matches"][0]["type"] == "audio"
    assert search(root, "--query", "name.txt", "--limit", "1")["truncated"]
    assert not search(root / "a.zip", "--query", "name.txt", "--limit", "1")["truncated"]
    assert not search(root, "--query", "missing")["matches"]
    for invalid in [[], ["--type", "nope"], ["--query", "[", "--mode", "regex"],
                    ["--query", "x", "--limit", "0"], ["--mode", "glob", "--query", "a", "--wrong"]]:
        search(root, *invalid, ok=False)

    version = subprocess.check_output([*engine, "--version"], text=True, timeout=10).strip()
    assert version.startswith("garbro-cli ")
    with connect(root) as c:
        c.request("server/discover", {"_meta": {"io.modelcontextprotocol/protocolVersion": "bad"}}, error=-32022)
        meta = {"io.modelcontextprotocol/protocolVersion": "2026-07-28",
                "io.modelcontextprotocol/clientInfo": {"name": "test", "version": "1"},
                "io.modelcontextprotocol/clientCapabilities": {}}
        assert c.request("server/discover", {"_meta": meta})["capabilities"]["tools"] == {}
        tools = c.request("tools/list", {"_meta": meta})["tools"]
        assert len(tools) == 5 and all(t["annotations"]["readOnlyHint"] for t in tools)
        c.request("tools/call", {"name": "garbro_extract", "_meta": meta}, error=-32602)
        assert not list(out.iterdir())

    with connect(root, out) as c:
        init = c.request("initialize", {"protocolVersion": "2025-11-25", "capabilities": {},
                                        "clientInfo": {"name": "tests", "version": "1"}})
        assert init["protocolVersion"] == "2025-11-25"
        assert version == "garbro-cli " + init["serverInfo"]["version"]
        c.send({"method": "notifications/initialized"})
        assert len(c.request("tools/list")["tools"]) == 6
        assert c.call("formats", query="ZIP")["total"] > 0
        c.request("no-such-method", error=-32601)
        for path in ["../out", str(out), "outside", "alias.zip", "loop", r"..\out"]:
            c.call("scan", path=path, ok=False)
        c.call("search", mode="glob", ok=False)
        c.call("search", query="x", extra=True, ok=False)
        scan = c.call("scan", progress=True)
        assert scan["total"] == 2 and scan["skipped"] == 1, scan
        assert c.notifications[0]["params"]["progressToken"] == "scan-1"
        c.call("extract", snapshot=scan["snapshot"], row=0, ok=False)
        found = c.call("search", path="sub", query="name")
        assert found["results"][0]["archive"] == "sub/b.zip"
        inspected = c.call("inspect", path="a.zip")
        c.call("page", snapshot=found["snapshot"], offset=0, ok=False)
        second = c.call("page", snapshot=inspected["snapshot"], offset=inspected["nextOffset"])
        assert inspected["total"] == 48 and len(second["results"]) == 8
        hit = c.call("search", query="台詞")
        assert hit["total"] == 1, hit
        for _ in range(2):
            artifact = c.call("extract", snapshot=hit["snapshot"], row=0)
            file = Path(artifact["file"])
            assert file.parent == out and file.read_bytes() == contents
            assert artifact["sha256"] == sha256(contents).hexdigest() and artifact["bytes"] == len(contents)
        assert len(list(out.iterdir())) == 2
        os.utime(root / "a.zip", (10000000, 10000000))
        c.call("extract", snapshot=hit["snapshot"], row=0, ok=False)
        c.call("extract", snapshot=hit["snapshot"], row=-1, ok=False)
        assert len(list(out.iterdir())) == 2
        c.request("ping")
        # Queue a search and cancel it over the same connection. A ping is a
        # barrier because the core processes operations in order.
        with zipfile.ZipFile(root / "batch.zip", "w") as batch:
            for i in range(2048):
                batch.writestr(f"file{i}.bin", b"x")
        c.send({"id": "cancel-me", "method": "tools/call", "params": {
            "name": "garbro_search", "arguments": {"path": ".", "query": "file"}}})
        c.send({"method": "notifications/cancelled", "params": {"requestId": "cancel-me"}})
        c.request("ping")
    p = subprocess.run([*engine, "--mcp", "--root", root, "--output", nested],
                       input=b"", capture_output=True, timeout=10)
    assert p.returncode != 0 and not p.stdout
    print("  [PASS] Cross-archive search, MCP protocols, scoped access, pagination and verified output")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as temp:
        main(Path(temp).resolve())
