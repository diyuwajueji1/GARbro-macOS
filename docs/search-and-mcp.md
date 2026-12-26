# Archive search and local MCP access

The app, command line and MCP server all use the C# format handlers bundled with GARbro. No Node.js installation or network service is required.

## Search archives

Choose **Edit → Search Archives…** (⇧⌘F). Start with a game folder, enter a name or select a file type, then click **Search**. Double-click a match to open its containing archive and select the file. The Back command returns to the previous location and filter.

```sh
cli=/Applications/GARbro.app/Contents/MacOS/garbro-cli
"$cli" search ./game --query startup
"$cli" search ./game --mode glob --query 'voice/**/*.ogg' --type audio
"$cli" search ./game --mode regex --query '(^|/)scene[0-9]+\.ks$' --json
"$cli" search ./game/data.zip --type image --limit 200
```

The search reads archive indexes and matches entry paths. It does not extract files or search file contents. Matching ignores case. A bare wildcard such as `*.png` matches at any depth. Patterns containing `/` start at the archive root. `*` stays within a path component and `**/` matches zero or more folders. Regular expressions use .NET's non-backtracking engine. Lookarounds and backreferences are unavailable.

Folder searches descend at most 16 levels, skip hidden files and symbolic links, and try files with registered archive extensions. To inspect a file with an unusual extension, pass the file itself. An archive inside another archive appears as an entry. Its contents are not searched recursively. Searches use the saved format settings without displaying parameter prompts.

The app and CLI return up to 1,000 matches by default. The CLI accepts `--limit` from 1 to 10,000. A separate character budget bounds the result list. A truncated result means a narrower search may show more files. Skipped candidates can include unreadable directories or unrecognized archives.

## Connect an MCP client

Create an entry in the client's stdio MCP configuration. Replace the two paths with the executable and an existing game directory on your Mac.

```json
{
  "mcpServers": {
    "garbro": {
      "command": "/Applications/GARbro.app/Contents/MacOS/garbro-cli",
      "args": ["--mcp", "--root", "/Volumes/Games/Example"]
    }
  }
}
```

The server uses [stdio](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/stdio). It handles both the `initialize` handshake used by 2025 clients and the `2026-07-28` discovery request. The app's internal `--server` protocol is separate.

Tool paths are relative to the configured input directory. The server rejects absolute paths, parent traversal and links below that directory. These checks apply to tool arguments. Format handlers run with the current user's permissions and may look up companion files. Use trusted local game folders. File and entry names are untrusted data and may be shared with the connected client.

| Tool | Example arguments | Result |
| --- | --- | --- |
| `garbro_formats` | `{"query":"ZIP"}` | Available handlers and write support |
| `garbro_scan` | `{"path":"data"}` | Recognized archives and entry counts |
| `garbro_search` | `{"query":"*.ks","mode":"glob"}` | Matching entries across archives |
| `garbro_inspect` | `{"path":"data/game.zip"}` | Entries in one archive |
| `garbro_page` | `{"snapshot":"…","offset":40}` | Next page of the same results |
| `garbro_extract` | `{"snapshot":"…","row":2}` | One verified output file when writing is enabled |

Scan, search and inspect replace the previous snapshot. Each snapshot contains at most 5,000 results. Use its `nextOffset` and `snapshot` to read another page of up to 40 rows. For formats, pass `offset` back to `garbro_formats` with the same query. The process handles one operation at a time. Clients can send a progress token and cancel a running request.

### Optional extraction

By default the client cannot request extraction. To enable it, append `"--output", "/Volumes/Exports/Example"` to the argument list. Choose an existing folder separate from the input tree. The tool only accepts rows from the latest search or inspection. It checks the archive modification time and entry metadata again before opening the stream.

Each call writes a new randomly named file, retains common image, audio and text extensions, and otherwise uses `.bin`. The result includes the archive entry name, output path, byte count and SHA-256. The server limits output to 256 MiB per file and reads it back before publishing it. This verifies the write. Checking decoder correctness requires an independent reference. The output limit does not bound memory used internally by format handlers. Files remain in the chosen folder until you remove them.

## Compatibility checks

```sh
python3 Tests/archive_search.py "$cli"
python3 Tests/compatibility.py --report /tmp/garbro-coverage.json -- "$cli"
python3 Tests/compatibility.py --compare ./game/data.zip ./reference -- "$cli"
```

For a reference comparison, export the archive with the Windows version of GARbro into an empty directory, keeping paths and original file formats. Use that directory as the second argument to `--compare`. Repeat the option for additional samples. The check extracts into temporary storage and compares normalized relative paths, file counts, sizes and SHA-256 digests. It fails on missing, extra or different files. Keep private samples and exports outside this repository.

The optional JSON report must be a new file. It inventories the handlers in the executable under test and records evidence from this run only. It contains no game paths or filenames.

| Evidence | Meaning |
| --- | --- |
| `registered` | The engine loaded the handler. No comparison in this report is attributed to it. |
| `round-trip` | This build created and reread the same archive. |
| `synthetic` | An independent writer generated the fixture. |
| `reference-matched` | The supplied reference directory matched this specific sample. |

A shared tag cannot identify a unique handler. The comparison is then recorded under `checks` only. A successful sample does not establish compatibility with every title or variant. The full regression suite also tests images, audio, navigation and other formats separately.

The search and comparison workflows were inspired by [garbro-mcp](https://github.com/Gh-Shinku/garbro-mcp). They use GARbro's own C# readers and the bundled CLI.
