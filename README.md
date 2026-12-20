# GARbro for macOS

An independent macOS port of [morkt’s GARbro](https://github.com/morkt/GARbro) for Macs with Apple silicon. Browse visual novel archives, preview images and audio, and extract the files you need.

[简体中文](#简体中文) · [Development history](https://github.com/diyuwajueji1/GARbro-macOS/commits/main/) · [License and credits](#license-and-credits)

**Early development.** There is no macOS download yet. The first milestone is to open a real archive with `garbro-cli`, list its files, and verify that the extracted bytes match the Windows version.

## What’s planned

- Browse an archive like a folder in Finder. Preview artwork on a checkerboard, play a voice clip, or switch a script between text and hex views before extracting anything.
- Save original files or convert selected images and audio. Create new archives for formats that support writing.
- Use `GARbro.app` and `garbro-cli` with the same format handlers. The app will bundle the .NET runtime so you can run it without installing .NET.

The [upstream format list](https://morkt.github.io/GARbro/supported.html) describes the Windows version. Reading, previewing, and writing each format need separate checks on macOS.

## Development

The Mac interface targets SwiftUI and AppKit, with ImageIO, Core Graphics, and AVFoundation for previews. The format engine targets .NET 10 on `osx-arm64`. Start with [GameRes](GameRes/) for the resource model and [ArcFormats](ArcFormats/) for individual format handlers. The original [Windows GUI](GUI/) and `GARbro.sln` are retained for reference.

The first macOS build is in progress. We will add the build command and minimum system version here after testing them on Apple Silicon.

### Reporting a format issue

Include the commit or release, macOS version, archive extension, and the action that failed. If the file opens in the Windows version, mention what it shows. If possible, attach a small, self-made test case. Omit original game assets, credentials, and personal file paths.

## 简体中文

GARbro for macOS 是 [GARbro](https://github.com/morkt/GARbro) 的独立原生移植版，面向搭载 Apple 芯片的 Mac，用于浏览视觉小说资源包、预览内容和提取文件。

**项目处于开发初期，暂未发布 Mac 安装包。** 首个目标是用 `garbro-cli` 打开真实资源包、列出文件，再逐字节比对 Mac 版与 Windows 原版提取的文件。

### 功能规划

- 像在访达里浏览文件夹一样浏览资源包。提取前可以查看图片透明区域、试听语音，或切换文本编码和十六进制视图。
- 保留原文件或按需转换图片、音频。支持写入的格式还可以创建新资源包。
- `GARbro.app` 与 `garbro-cli` 共用格式解析器。计划在应用内打包 .NET 运行时，使用时无需另装 .NET。

[原版格式列表](https://morkt.github.io/GARbro/supported.html) 可供参考。Mac 版会分别验证每种格式的读取、预览和写入能力。

### 构建与反馈

界面计划使用 SwiftUI 和 AppKit，图片和音频预览采用 ImageIO、Core Graphics 与 AVFoundation。格式引擎基于 .NET 10（`osx-arm64`）。仓库中的 `GARbro.sln` 供 Windows 原版使用。Mac 版的构建命令和最低系统版本将在实测后公布。

反馈兼容性问题时，请注明提交号或版本号、macOS 版本、文件扩展名、失败的操作，以及 Windows 原版处理同一文件的结果。请勿公开上传游戏原始资源、密码或包含个人路径的日志。

## License and credits

The macOS port is licensed under [GNU GPL version 2 only](LICENSE) (`GPL-2.0-only`). This port started from [GARbro at `b09ee457`](https://github.com/morkt/GARbro/tree/b09ee4570ccb1daf6ac56710ee8934dc0b8baeb0), © 2014–2020 morkt. See the [original MIT notice](LICENSE-UPSTREAM-MIT) and [third-party notices](THIRD_PARTY_NOTICES.md).

Thanks to the original GARbro translators.

- Japanese — [haniwa55](https://github.com/haniwa55)
- Korean — [mireado](https://github.com/mireado), [overworks](https://github.com/overworks)
- Simplified Chinese — [elasticblitz](https://github.com/elasticblitz), [PeratX](https://github.com/PeratX), [taroxd](https://github.com/taroxd)
