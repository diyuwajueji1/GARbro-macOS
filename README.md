# GARbro for macOS

An independent port of [morkt’s GARbro](https://github.com/morkt/GARbro) for Macs with Apple silicon. Browse visual novel archives, preview images and audio, and extract individual files directly on macOS.

[简体中文](#简体中文) · [Development history](https://github.com/diyuwajueji1/GARbro-macOS/commits/main/) · [License and credits](#license-and-credits)

**[Download an Apple silicon prerelease](https://github.com/diyuwajueji1/GARbro-macOS/releases)** · [CI](https://github.com/diyuwajueji1/GARbro-macOS/actions/workflows/ci.yml)

Open the DMG and drag `GARbro.app` into Applications. The app and standalone CLI both include the .NET runtime. Builds target macOS 14 or later. CI runs on macOS 15, and macOS 14 still needs testing. Public alpha builds are ad hoc signed and have no Apple notarization. macOS may block the first launch.

## Features

- Browse an archive like a folder in Finder. Preview artwork on a checkerboard, play a voice clip, or switch a script between text and hex views before extracting anything.
- Save original files or convert selected images and audio. Create new archives for formats that support writing.
- Use Back and Forward to return to previously visited folders, including those inside nested archives.
- Convert images to PNG, BMP, TGA, JPEG or TIFF. Export audio as WAV or Ogg Vorbis (mono or stereo). WMA decoding uses an external FFmpeg at `/opt/homebrew/bin/ffmpeg`, `/usr/local/bin/ffmpeg` or the absolute path in `GARBRO_FFMPEG`.

The [upstream format list](https://morkt.github.io/GARbro/supported.html) describes the Windows version. Reading, previewing, and writing each format need separate checks on macOS.

## Command line

The following examples use the CLI bundled with the app. The standalone CLI tarball includes the same executable and its supporting files. Keep them together.

```sh
cli=/Applications/GARbro.app/Contents/MacOS/garbro-cli
"$cli" status
"$cli" list game.zip --json
"$cli" extract game.zip -o scripts --filter '*.ks'
"$cli" convert music.wav -o music.ogg
"$cli" create output.zip --format ZIP ./assets
```

Extraction skips existing files by default. Add `--overwrite` to replace them. A filter with no matches writes nothing. With `--flat`, duplicate output names in a batch get a numeric suffix. A successful `create` replaces the named archive. A failed or canceled creation leaves the prior file in place.

For clients using `--server`, pass the latest archive listing’s `sessionId` to `extract`. Omit `entries` for all files in the current folder, or pass an array of entry names. An empty array extracts nothing.

## Build and test

Use an Apple silicon Mac with Xcode Command Line Tools, Swift 5.10 or later, Python 3 and the .NET 10 SDK. The build looks for `.dotnet/dotnet` in the repository, then `dotnet` on PATH. Set `DOTNET_BIN` to choose another SDK.

```sh
./scripts/build-macos.sh
./scripts/test-macos.sh
./scripts/package-release.sh local
```

The build produces `dist/GARbro.app` and `dist/engine/garbro-cli`. Packaging recreates `dist/release/` with a DMG, CLI tarball and SHA-256 checksums.

| Component | Design |
| --- | --- |
| `GARbro.app` | SwiftUI and AppKit for browsing, ImageIO and Core Graphics for images, AVFoundation for playback |
| `garbro-cli` | A standalone command-line tool, also bundled with the app |
| Shared engine | C# and .NET 10 (`osx-arm64`), using [GameRes](GameRes/) and the format handlers in [ArcFormats](ArcFormats/), [Legacy](Legacy/), and [Experimental](Experimental/) |

The [original GUI](GUI/) and `GARbro.sln` target Windows.

### Reporting a format issue

When [opening an issue](https://github.com/diyuwajueji1/GARbro-macOS/issues), include the commit or release, macOS version, archive extension, and the action that failed. If the file opens in the Windows version, mention what it shows. If possible, attach a small, self-made test case. Omit original game assets, credentials, and personal file paths.

## 简体中文

GARbro for macOS 是 [GARbro](https://github.com/morkt/GARbro) 的独立原生移植版，面向搭载 Apple 芯片的 Mac，用于浏览视觉小说资源包、预览内容和提取文件。

**[下载 Apple 芯片版预发布包](https://github.com/diyuwajueji1/GARbro-macOS/releases)** · [查看构建状态](https://github.com/diyuwajueji1/GARbro-macOS/actions/workflows/ci.yml)

打开 DMG，将 `GARbro.app` 拖入“应用程序”。应用与独立 CLI 均已内置 .NET 运行时。目标系统为 macOS 14 及以上，CI 在 macOS 15 上运行，最低版本仍待实机验证。Alpha 版使用临时签名，未经 Apple 公证，首次启动时系统可能会拦截。

### 使用说明

- 像在访达里浏览文件夹一样浏览资源包。提取前可以查看图片透明区域、试听语音，或切换文本编码和十六进制视图。
- 保留原文件或按需转换图片、音频。支持写入的格式还可以创建新资源包。
- “上一页”和“下一页”可返回访问过的位置，包括嵌套归档内的子目录。
- 图片可转为 PNG、BMP、TGA、JPEG 或 TIFF。音频可导出 WAV 或单声道、双声道 Ogg Vorbis。WMA 解码需要自行安装 FFmpeg，支持 Homebrew 默认路径，也可以通过 `GARBRO_FFMPEG` 指定绝对路径。

[命令行示例](#command-line)中的提取命令默认跳过已有文件，指定 `--overwrite` 才会覆盖。筛选无匹配时不会写出文件。使用 `--flat` 忽略目录结构时，同批重名文件会自动加序号。`create` 成功时会替换目标归档，失败或取消会保留旧文件。

[原版格式列表](https://morkt.github.io/GARbro/supported.html) 可供参考。Mac 版会分别验证每种格式的读取、预览和写入能力。

### 构建与反馈

在 Apple 芯片 Mac 上安装 Xcode 命令行工具、Swift 5.10 或更新版本、Python 3 和 .NET 10 SDK。参照[构建与测试命令](#build-and-test)在仓库根目录执行。应用生成在 `dist/GARbro.app`，独立 CLI 位于 `dist/engine/`。打包脚本会重新创建 `dist/release/`。

界面采用 SwiftUI 和 AppKit，图片与音频预览使用 ImageIO、Core Graphics 和 AVFoundation。独立命令行工具也会随应用提供，二者共用 .NET 10（`osx-arm64`）格式引擎。仓库中的 `GARbro.sln` 用于构建 Windows 原版。

[反馈兼容性问题](https://github.com/diyuwajueji1/GARbro-macOS/issues)时，请注明提交号或版本号、macOS 版本、文件扩展名、失败的操作，以及 Windows 原版处理同一文件的结果。请勿公开上传游戏原始资源、密码或包含个人路径的日志。

本移植版采用 [GPLv2](LICENSE)（仅限第 2 版），保留[原版 MIT 许可声明](LICENSE-UPSTREAM-MIT)和[第三方声明](THIRD_PARTY_NOTICES.md)。

## License and credits

The macOS port is licensed under [GNU GPL version 2 only](LICENSE) (`GPL-2.0-only`). This port started from [GARbro at `b09ee457`](https://github.com/morkt/GARbro/tree/b09ee4570ccb1daf6ac56710ee8934dc0b8baeb0), © 2014–2020 morkt. See the [original MIT notice](LICENSE-UPSTREAM-MIT) and [third-party notices](THIRD_PARTY_NOTICES.md).

Thanks to the original GARbro translators.

- Japanese — [haniwa55](https://github.com/haniwa55)
- Korean — [mireado](https://github.com/mireado), [overworks](https://github.com/overworks)
- Simplified Chinese — [elasticblitz](https://github.com/elasticblitz), [PeratX](https://github.com/PeratX), [taroxd](https://github.com/taroxd)
