# GARbro for macOS

[English](README.md) · [版本下载](https://github.com/diyuwajueji1/GARbro-macOS/releases) · [问题反馈](https://github.com/diyuwajueji1/GARbro-macOS/issues)

GARbro for macOS 是 [morkt/GARbro](https://github.com/morkt/GARbro) 的非官方 macOS 移植版，用于浏览、提取和创建视觉小说的资源包。图形界面采用 SwiftUI 和 AppKit 开发，与命令行工具 `garbro-cli` 共用 C# 格式解析引擎。

## 安装

支持搭载 Apple 芯片（arm64）且运行 macOS 14 或更高版本的 Mac。[自动化测试](https://github.com/diyuwajueji1/GARbro-macOS/actions/workflows/ci.yml)在 macOS 15 上运行，macOS 14 尚未实测。

[发布页](https://github.com/diyuwajueji1/GARbro-macOS/releases)提供两种安装包，均已包含 .NET 运行时。

| 文件 | 安装方式 |
| --- | --- |
| `.dmg` | 打开磁盘映像，将 `GARbro.app` 拖入“应用程序”文件夹。应用内含 `garbro-cli`。 |
| `.tar.gz` | 解压独立命令行工具，保持解压后的目录结构不变。 |

发行包使用临时签名（ad hoc），未经 Apple 公证，首次启动时 macOS 可能会阻止应用运行。

## 功能

- 浏览嵌套资源包，按文件或目录提取资源。
- 预览图片、播放音频，以文本或十六进制查看脚本。文本编码支持 Shift-JIS（CP932）、GBK、Big5 和 UTF-8 等。
- 图片可转换为 PNG、BMP、TGA、JPEG 或 TIFF，音频可转换为 WAV 或 Ogg Vorbis（单声道或双声道）。
- 按指定格式和参数创建资源包。可通过 `garbro-cli formats --type archive --writable` 查看支持写入的格式。

WMA 解码需要另行安装 FFmpeg。程序依次检查 `/opt/homebrew/bin/ffmpeg` 和 `/usr/local/bin/ffmpeg`。安装在其他位置时，可通过环境变量 `GARBRO_FFMPEG` 指定可执行文件的绝对路径。

[原版格式列表](https://morkt.github.io/GARbro/supported.html)适用于 Windows 版。macOS 版的回归测试覆盖 XP3、ZIP、RPA、NSA、SAR 和 YPF 六种格式，验证打包后提取的文件与原文件逐字节一致。不同游戏对同一格式的实现可能存在差异。

## 浏览资源包

双击列表中的资源包，或把资源包拖入窗口。选中左侧文件即可在右侧预览。双击 `..` 返回上一级。需要查看偏移量时，右键点按表头，勾选“偏移量”。

| 操作 | 快捷键 |
| --- | --- |
| 打开资源包或文件夹 | ⌘O |
| 编辑路径 | ⌘L |
| 打开所选项目 / 返回上一级 | 回车 / ⌘↑ |
| 返回 / 前进 | ⌘[ / ⌘] |
| 在列表中选择下一项 | 空格 |
| 按通配符追加选择，如 `*.png` | ⇧⌘M |
| 创建资源包 | F3 或 ⇧⌘N |
| 提取 | F4 或 ⌘E |
| 刷新 | F5 或 ⌘R |
| 转换所选文件 | F6 或 ⇧⌘K |
| 显示或隐藏预览 | ⌥⌘P |

筛选后未选中任何项目时，“提取”默认只处理当前列表中匹配的文件。选中文件夹时，会一并提取其中的全部文件，包括不符合筛选条件的文件。提取前可在对话框中确认范围。

## 命令行

```sh
cli=/Applications/GARbro.app/Contents/MacOS/garbro-cli

"$cli" status
"$cli" formats --type archive --writable
"$cli" list game.zip --json
"$cli" extract game.zip -o scripts --filter '*.ks'
"$cli" convert music.wav -o music.ogg
"$cli" create output.zip --format ZIP ./assets
```

`extract` 以当前工作目录为基准解析相对路径，默认跳过已有文件。指定 `--overwrite` 可覆盖已有文件。筛选无匹配项时不写入文件。使用 `--flat` 忽略目录结构时，同批次的重名文件会自动添加序号。

`create` 仅在写入成功后替换目标资源包。操作取消或写入失败时保留原文件。

通过 `--server` 使用 JSON-RPC 时，`extract` 请求须包含当前目录列表返回的 `sessionId`。省略 `entries` 表示提取整个目录，传入空数组表示不提取任何文件。

## 构建与测试

构建需要 Xcode 命令行工具、Swift 5.10 或更高版本、Python 3 和 .NET 10 SDK。构建脚本优先使用仓库内的 `.dotnet/dotnet`，随后查找 `PATH` 中的 `dotnet`。也可通过 `DOTNET_BIN` 指定可执行文件路径。

```sh
./scripts/build-macos.sh
./scripts/test-macos.sh
./scripts/package-release.sh local
```

构建产物为 `dist/GARbro.app` 和 `dist/engine/garbro-cli`。打包脚本会重新创建 `dist/release/`，生成 DMG、命令行压缩包和 SHA-256 校验文件。

macOS 版源码位于 [MacApp](MacApp/) 和 [MacEngine](MacEngine/)。[原版图形界面](GUI/)和 `GARbro.sln` 用于 Windows 版构建。

## 问题反馈

[提交问题](https://github.com/diyuwajueji1/GARbro-macOS/issues)时，请注明游戏名称、资源包扩展名、macOS 和 GARbro 版本、复现步骤及报错信息。如已在 Windows 原版上测试，请一并说明结果。请勿上传游戏资源、密码或含个人路径的日志。

## 许可与致谢

macOS 版基于 [GARbro `b09ee457`](https://github.com/morkt/GARbro/tree/b09ee4570ccb1daf6ac56710ee8934dc0b8baeb0)（© 2014–2020 morkt），采用 [GNU GPL 第 2 版](LICENSE)（`GPL-2.0-only`）。详见[上游 MIT 许可声明](LICENSE-UPSTREAM-MIT)、[第三方声明](THIRD_PARTY_NOTICES.md)及[原版翻译者名单](README.md#license-and-credits)。
