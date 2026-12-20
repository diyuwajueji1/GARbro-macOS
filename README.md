# GARbro for macOS

An independent port of [morkt’s GARbro](https://github.com/morkt/GARbro) for Macs with Apple silicon. The goal is to browse visual novel archives, preview images and audio, and extract individual files directly on macOS.

[简体中文](#简体中文) · [Development history](https://github.com/diyuwajueji1/GARbro-macOS/commits/main/) · [License and credits](#license-and-credits)

**Early development.** There is no macOS download yet. The first milestone is to open a real archive with `garbro-cli`, list its files, and verify that the extracted bytes match the Windows version.

## What’s planned

- Browse an archive like a folder in Finder. Preview artwork on a checkerboard, play a voice clip, or switch a script between text and hex views before extracting anything.
- Save original files or convert selected images and audio. Create new archives for formats that support writing.
- Use `GARbro.app` and `garbro-cli` with the same format handlers. The app will bundle the .NET runtime so you can run it without installing .NET.

The [upstream format list](https://morkt.github.io/GARbro/supported.html) describes the Windows version. Reading, previewing, and writing each format need separate checks on macOS.

## Development

**Target platform** — macOS 14 Sonoma or later on Apple silicon. The minimum version still needs testing. Build and test commands will follow once the first Mac build has been verified.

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

**项目处于开发初期，暂未发布 Mac 安装包。** 首个目标是用 `garbro-cli` 打开真实资源包、列出文件，再逐字节比对 Mac 版与 Windows 原版提取的文件。

### 功能规划

- 像在访达里浏览文件夹一样浏览资源包。提取前可以查看图片透明区域、试听语音，或切换文本编码和十六进制视图。
- 保留原文件或按需转换图片、音频。支持写入的格式还可以创建新资源包。
- `GARbro.app` 与 `garbro-cli` 共用格式解析器。计划在应用内打包 .NET 运行时，使用时无需另装 .NET。

[原版格式列表](https://morkt.github.io/GARbro/supported.html) 可供参考。Mac 版会分别验证每种格式的读取、预览和写入能力。

### 构建与反馈

**目标平台为搭载 Apple 芯片的 Mac，计划支持 macOS 14 Sonoma 及以上版本。** 最低版本仍需实测。构建与测试命令将在首次验证通过后公布。

界面采用 SwiftUI 和 AppKit，图片与音频预览使用 ImageIO、Core Graphics 和 AVFoundation。独立命令行工具也会随应用提供，二者共用 .NET 10（`osx-arm64`）格式引擎。仓库中的 `GARbro.sln` 用于构建 Windows 原版。

[反馈兼容性问题](https://github.com/diyuwajueji1/GARbro-macOS/issues)时，请注明提交号或版本号、macOS 版本、文件扩展名、失败的操作，以及 Windows 原版处理同一文件的结果。请勿公开上传游戏原始资源、密码或包含个人路径的日志。

本移植版采用 [GPLv2](LICENSE)（仅限第 2 版），保留[原版 MIT 许可声明](LICENSE-UPSTREAM-MIT)和[第三方声明](THIRD_PARTY_NOTICES.md)。

## License and credits

The macOS port is licensed under [GNU GPL version 2 only](LICENSE) (`GPL-2.0-only`). This port started from [GARbro at `b09ee457`](https://github.com/morkt/GARbro/tree/b09ee4570ccb1daf6ac56710ee8934dc0b8baeb0), © 2014–2020 morkt. See the [original MIT notice](LICENSE-UPSTREAM-MIT) and [third-party notices](THIRD_PARTY_NOTICES.md).

Thanks to the original GARbro translators.

- Japanese — [haniwa55](https://github.com/haniwa55)
- Korean — [mireado](https://github.com/mireado), [overworks](https://github.com/overworks)
- Simplified Chinese — [elasticblitz](https://github.com/elasticblitz), [PeratX](https://github.com/PeratX), [taroxd](https://github.com/taroxd)
