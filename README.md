# GARbro for macOS

[简体中文](README.zh-CN.md) · [Releases](https://github.com/diyuwajueji1/GARbro-macOS/releases) · [Issues](https://github.com/diyuwajueji1/GARbro-macOS/issues)

GARbro for macOS is an unofficial port of [morkt/GARbro](https://github.com/morkt/GARbro) for Apple silicon. It supports browsing, extracting and creating visual novel resource archives. The native app uses SwiftUI and AppKit. It shares its C# format handlers with the `garbro-cli` command-line tool.

## Installation

Requires macOS 14 or later on Apple silicon (arm64). [CI](https://github.com/diyuwajueji1/GARbro-macOS/actions/workflows/ci.yml) runs on macOS 15. macOS 14 remains untested.

[Download v1.1.0](https://github.com/diyuwajueji1/GARbro-macOS/releases/latest). The DMG and standalone CLI archive both include the .NET runtime.

| Package | Installation |
| --- | --- |
| `.dmg` | Drag `GARbro.app` to Applications. The app includes `garbro-cli`. |
| `.tar.gz` | Extract the standalone CLI and keep the executable and its supporting files together. |

Release builds are ad hoc signed and have not been notarized by Apple. macOS may block the first launch.

## Features

- Browse nested archives and extract individual files or directories.
- Preview images, play audio and inspect scripts as text or hexadecimal data. Text encodings include Shift-JIS (CP932), GBK, Big5 and UTF-8.
- Convert images to PNG, BMP, TGA, JPEG or TIFF and audio to WAV or Ogg Vorbis (mono or stereo).
- Create archives with format-specific options. Use `garbro-cli formats --type archive --writable` to list the available formats.

WMA decoding requires FFmpeg. GARbro checks `/opt/homebrew/bin/ffmpeg` and `/usr/local/bin/ffmpeg`. For other installations, set `GARBRO_FFMPEG` to the absolute path of the executable.

## Format support

Version 1.1.0 adds archive handlers and image decoders from [GARbro-Mod](https://github.com/nanami5270/GARbro-Mod/tree/e5de6d7ce057dae3ad81eacb11824d8df3144656). The app includes 653 archive handlers, 21 of which can also create archives.

| Format | Support on macOS |
| --- | --- |
| Electron ASAR, HuneX HFA, NEKO WORKs EXFS | Browse and extract. ASAR links and external files are skipped. |
| Entergram PAC, standalone EVB | Browse and extract. PAC supports non-streaming QuickLZ levels 1 and 3. |
| NeXAS PAC | Mode 7 archives can contain both stored and Zstandard-compressed files. |
| RealLive | Read single-entry OVK archives, preview G00 and G01 images, and browse individual frames. |
| Leaf PAK | Read and create `PAK/LAC` and `PAK/KCAP`. Both store filenames without directories. |
| PlayStation TIM, KTX, YU-RIS YDG | Preview and convert. For PS2 TIM2 images, choose the alpha mode in **Formats & Settings**. |

GARbro for macOS uses [GARbro-Mod’s `Formats.dat`](https://github.com/nanami5270/GARbro-Mod/tree/e5de6d7ce057dae3ad81eacb11824d8df3144656/ArcFormats/Resources). It contains 1,235 game filename mappings. Version 1.1.0 loads all 78 format profiles. Both the original and Mod databases report v148. Check **Formats & Settings** or run `garbro-cli status` to see which database is active.

Run `garbro-cli formats` to see the full list for your build. The [original format list](https://morkt.github.io/GARbro/supported.html) covers the Windows version. Games using the same extension may use different archive layouts.

## Browsing archives

Double-click an archive or drop it onto the window. Select a file on the left to preview it on the right. Double-click an audio file or press Return to play it from the beginning. Double-click `..` to go up one level. Back and Forward restore the filter and selection. To see file offsets, Control-click a column header and enable **Offset**.

| Action | Shortcut |
| --- | --- |
| Open an archive or folder | ⌘O |
| Edit the path | ⌘L |
| Open selection / go up | Return / ⌘↑ |
| Back / forward | ⌘[ or Backspace / ⌘] |
| Next item in the file list | Space |
| Filter by name | ⌥⌘F |
| Search across archives | ⇧⌘F |
| Add matching names to the selection, e.g. `*.png` | + or ⇧⌘M |
| Create an archive | F3 or ⇧⌘N |
| Extract | F4 or ⌘E |
| Refresh | F5 or ⌘R |
| Convert selected files | F6 or ⇧⌘K |
| Show or hide the preview | ⌥⌘P |

Choose **Edit → Search Archives…** to find files across a game folder. For example, choose **Wildcard** and enter `*.ks` to find matching script names. You can also use a substring, a regular expression or a file type. Double-click a result to open its archive and select the file. Search reads the indexes of recognized archives in the folder and its subfolders. It does not search file contents or descend into nested archives.

**Select by Mask** lists extensions in the current view. Picking a pattern adds matching items to your selection.

With a filter active and nothing selected, **Extract** defaults to the visible files only. Selecting a folder includes its contents, even if individual files do not match the filter. Check the scope in the extraction dialog before proceeding.

The file list numbers duplicate entries. Filename masks and **Copy Names** use the original names. If another program replaces an open archive, press F5 or ⌘R to reload it from disk.

Use **Formats & Settings** to change filename encodings, JPEG quality and other format preferences. **Save** writes your changes to `~/Library/Application Support/GARbro/FormatSettings.json`. The app and CLI both read this file at startup.

## Command line

```sh
cli=/Applications/GARbro.app/Contents/MacOS/garbro-cli

"$cli" --version
"$cli" status
"$cli" formats
"$cli" settings
"$cli" formats --type archive --writable
"$cli" list game.zip --json
"$cli" search ./game --mode glob --query '*.ks' --json
"$cli" extract game.zip -o scripts --filter '*.ks'
"$cli" convert music.wav -o music.ogg
"$cli" create output.zip --format ZIP ./assets
```

`extract` resolves relative paths from the current working directory and skips existing files unless `--overwrite` is set. A filter with no matches writes no files. If two files in the same batch would write to the same path, the second receives a numeric suffix even with `--overwrite`.

Both `--filter '*.ks'` and `--filter='*.ks'` are accepted. To select specific paths, use one or more `--entry` options instead of `--filter`. If a path occurs more than once in the archive, `--entry` extracts every occurrence.

`create` replaces the destination only after a successful write. Canceling the operation or encountering a write error leaves the existing archive intact. Use `garbro-cli params XP3` to list read options and `garbro-cli params XP3 --creation` to list write options. The creation menu excludes schemes that require an external game plug-in or use an unsupported filename layout.

XP3 paths are limited to 256 UTF-16 code units, including directory names. Version 3 treats paths that differ only in case as duplicates. Keep the folder structure when different directories contain files with the same name. If paths still conflict, rename the files or use version 2.

For DxLib 8, choose a preset or enter a password manually. GARbro uses the archive’s code page for the password and filenames, with CP932 as the fallback. The CLI still accepts the former `BIN/DXLIB` tag for parameter lookup and format search. Results use `DXA8`.

For JSON-RPC clients using `--server`, `extract` requires the current directory listing's `sessionId`. Omit `entries` to extract the entire directory. An empty array selects no files. When a row has a `selectionKey`, use it in place of `name` for preview, navigation and extraction. Read the new keys after a refresh.

## Local MCP server

Configure a stdio client to run the bundled CLI with `--mcp --root /path/to/game`. It can list installed handlers, scan the folder, inspect archives and search their entries. To allow extraction, add `--output /path/to/exports` and choose an existing folder outside the game directory. Output files always receive new names.

See [client configuration and tool examples](docs/search-and-mcp.md#connect-an-mcp-client).

## Build and test

The build requires Xcode Command Line Tools, Swift 5.10 or later, Python 3.9 or later and the .NET 10 SDK. The build script checks `.dotnet/dotnet` in the repository before searching `PATH`. Set `DOTNET_BIN` to override the SDK path.

```sh
./scripts/build-macos.sh
./scripts/test-macos.sh
./scripts/package-release.sh local
```

The build produces `dist/GARbro.app` and `dist/engine/garbro-cli`. The packaging script mounts the DMG, unpacks the CLI, verifies the signatures and runs both copies of the engine before writing the packages and SHA-256 checksums to `dist/release/`.

The [regression tests](Tests/) use synthetic files. They compare extracted bytes for XP3, ZIP, RPA, NSA, SAR, YPF and both Leaf PAK variants, and check decoded pixels for TIM, TIM2, KTX and YDG. The [compatibility check](docs/search-and-mcp.md#compatibility-checks) can also compare an archive with a raw export from GARbro for Windows.

The macOS sources are in [MacApp](MacApp/) and [MacEngine](MacEngine/). The [original GUI](GUI/) and `GARbro.sln` target Windows.

## Reporting issues

Include the game title, archive extension, macOS and GARbro versions, steps to reproduce and any error messages in the [issue report](https://github.com/diyuwajueji1/GARbro-macOS/issues). If available, include the result from the Windows version. Omit game assets, passwords and personal paths.

## License and credits

The macOS port is licensed under [GNU GPL version 2 only](LICENSE) (`GPL-2.0-only`). This port started from [GARbro at `b09ee457`](https://github.com/morkt/GARbro/tree/b09ee4570ccb1daf6ac56710ee8934dc0b8baeb0), © 2014–2020 morkt. See the [original MIT notice](LICENSE-UPSTREAM-MIT) and [third-party notices](THIRD_PARTY_NOTICES.md).

The code page initializer and Unity SpVM index reader come from [crskycode’s .NET 10 branch](https://github.com/crskycode/GARbro/tree/5a802fcd16cc418e750031b8decaa5c743e8886e).

Thanks to the original GARbro translators.

- Japanese — [haniwa55](https://github.com/haniwa55)
- Korean — [mireado](https://github.com/mireado), [overworks](https://github.com/overworks)
- Simplified Chinese — [elasticblitz](https://github.com/elasticblitz), [PeratX](https://github.com/PeratX), [taroxd](https://github.com/taroxd)
