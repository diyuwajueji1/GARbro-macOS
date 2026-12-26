# GARbro for macOS

[English](README.md) · [版本下载](https://github.com/diyuwajueji1/GARbro-macOS/releases) · [问题反馈](https://github.com/diyuwajueji1/GARbro-macOS/issues)

GARbro for macOS 是 [morkt/GARbro](https://github.com/morkt/GARbro) 的非官方 macOS 移植版，用于浏览、提取和创建视觉小说的资源包。图形界面采用 SwiftUI 和 AppKit 开发，与命令行工具 `garbro-cli` 共用 C# 格式解析引擎。

## 安装

支持搭载 Apple 芯片（arm64）且运行 macOS 14 或更高版本的 Mac。[自动化测试](https://github.com/diyuwajueji1/GARbro-macOS/actions/workflows/ci.yml)在 macOS 15 上运行，macOS 14 尚未实测。

[下载 v1.1.0 正式版](https://github.com/diyuwajueji1/GARbro-macOS/releases/latest)。DMG 和独立命令行工具均已包含 .NET 运行时。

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

## 格式支持

1.1.0 从 [GARbro-Mod](https://github.com/nanami5270/GARbro-Mod/tree/e5de6d7ce057dae3ad81eacb11824d8df3144656) 引入了新的资源包处理器和图像解码器。现有 653 个资源包处理器，其中 21 个支持创建资源包。

| 格式 | macOS 版支持情况 |
| --- | --- |
| Electron ASAR、HuneX HFA、NEKO WORKs EXFS | 可浏览和提取。ASAR 会跳过链接和存放在包外的文件。 |
| Entergram PAC、独立 EVB 文件 | 可浏览和提取。PAC 支持非流式 QuickLZ 1 级和 3 级压缩。 |
| NeXAS PAC | 支持模式 7，按条目读取未压缩数据或解压 Zstandard 数据。 |
| RealLive | 支持单条语音的 OVK 包，可预览 G00、G01 图片并浏览多帧图像。 |
| Leaf PAK | 可读取和创建 `PAK/LAC`、`PAK/KCAP`。两种格式都只保留文件名，不保留目录层级。 |
| PlayStation TIM、KTX、YU-RIS YDG | 可预览和转换。PS2 的 TIM2 图片可以在“格式与设置”中调整透明通道。 |

macOS 版使用 [GARbro-Mod 的 `Formats.dat`](https://github.com/nanami5270/GARbro-Mod/tree/e5de6d7ce057dae3ad81eacb11824d8df3144656/ArcFormats/Resources)，包含 1,235 条游戏文件名映射。1.1.0 可加载全部 78 组格式配置。原版和 Mod 版参数库都标为 v148，可在“格式与设置”中查看来源，也可运行 `garbro-cli status` 查看加载情况。

运行 `garbro-cli formats` 可查看当前安装版本的完整列表。[原版格式列表](https://morkt.github.io/GARbro/supported.html)适用于 Windows 版。不同游戏即使使用同一扩展名，资源包结构也可能不同。

## 浏览资源包

双击列表中的资源包，或把资源包拖入窗口。选中左侧文件即可在右侧预览。双击音频文件或按回车可从头播放。双击 `..` 返回上一级。返回或前进时会恢复筛选条件和所选项目。需要查看偏移量时，右键点按表头，勾选“偏移量”。

| 操作 | 快捷键 |
| --- | --- |
| 打开资源包或文件夹 | ⌘O |
| 编辑路径 | ⌘L |
| 打开所选项目 / 返回上一级 | 回车 / ⌘↑ |
| 返回 / 前进 | ⌘[ 或退格键 / ⌘] |
| 在列表中选择下一项 | 空格 |
| 按名称筛选 | ⌥⌘F |
| 跨包搜索 | ⇧⌘F |
| 按通配符追加选择，如 `*.png` | + 或 ⇧⌘M |
| 创建资源包 | F3 或 ⇧⌘N |
| 提取 | F4 或 ⌘E |
| 刷新 | F5 或 ⌘R |
| 转换所选文件 | F6 或 ⇧⌘K |
| 显示或隐藏预览 | ⌥⌘P |

在“编辑”菜单中选择“跨包搜索”，选好游戏目录后，切换到“通配符”并输入 `*.ks` 就能查找各资源包中的 KS 脚本。也可以按关键词、正则表达式或文件类型搜索。双击结果会打开对应资源包并选中文件。搜索只读取当前目录和子目录中已识别资源包的索引，不搜索文件正文，也不会继续打开包内嵌套的资源包。

“按通配符选择”会列出当前列表中的扩展名。选好模式后，匹配的文件会追加到已有选择中。

筛选后未选中任何项目时，“提取”默认只处理当前列表中匹配的文件。选中文件夹时，会一并提取其中的全部文件，包括不符合筛选条件的文件。提取前可在对话框中确认范围。

列表中的同名文件会标上序号。按通配符选择或复制文件名时，使用包内的原始文件名。若其他程序替换了正在浏览的资源包，按 F5 或 ⌘R 可从磁盘重新读取。

在“格式与设置”中可更改文件名编码、JPEG 压缩质量等选项。点按“保存”后，应用和命令行工具会在下次启动时读取同一份设置。设置文件位于 `~/Library/Application Support/GARbro/FormatSettings.json`。

## 命令行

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

`extract` 以当前工作目录为基准解析相对路径，默认跳过已有文件。指定 `--overwrite` 可覆盖已有文件。筛选无匹配项时不写入文件。同批次的输出文件重名时会自动添加序号，即使指定了 `--overwrite` 也会保留两份。

`--filter '*.ks'` 和 `--filter='*.ks'` 等效。也可以重复指定 `--entry` 按路径提取。两种选项不能混用。包内同一路径出现多次时，`--entry` 会提取所有同名条目。

`create` 仅在写入成功后替换目标资源包。操作取消或写入失败时保留原文件。运行 `garbro-cli params XP3` 查看读取方案，加上 `--creation` 查看写入方案。创建菜单会排除依赖外部游戏插件或使用特殊文件名格式且无法正确写入的方案。

XP3 包内路径最长为 256 个 UTF-16 代码单元，包含目录名。版本 3 将仅大小写不同的路径视为同名。不同目录中有同名文件时，请保留目录结构。如果路径仍有冲突，请重命名文件或使用版本 2。

打开 DxLib 8 资源包时，可选择预设或手动输入密码。手动输入的密码和文件名按包内指定的编码处理。编码缺失或不受支持时使用 CP932。命令行查询参数和搜索格式时仍可使用旧标识 `BIN/DXLIB`，结果统一显示为 `DXA8`。

通过 `--server` 使用 JSON-RPC 时，`extract` 请求须包含当前目录列表返回的 `sessionId`。省略 `entries` 表示提取整个目录，传入空数组表示不提取任何文件。对于带有 `selectionKey` 的条目，预览、打开和提取时请用该值代替 `name`。刷新后需重新获取列表中的标识。

## 本地 MCP 服务

在支持 stdio 的客户端中，将启动命令设为应用内的 `garbro-cli`，参数为 `--mcp --root /游戏目录`。默认可以查询格式、扫描目录、查看资源包和搜索文件。需要提取文件时，再用 `--output /导出目录` 指定一个已有的独立目录。每次提取都会创建新文件。

[客户端配置与工具示例](docs/search-and-mcp.md#connect-an-mcp-client)

## 构建与测试

构建需要 Xcode 命令行工具、Swift 5.10 或更高版本、Python 3.9 或更高版本和 .NET 10 SDK。构建脚本优先使用仓库内的 `.dotnet/dotnet`，随后查找 `PATH` 中的 `dotnet`。也可通过 `DOTNET_BIN` 指定可执行文件路径。

```sh
./scripts/build-macos.sh
./scripts/test-macos.sh
./scripts/package-release.sh local
```

构建产物为 `dist/GARbro.app` 和 `dist/engine/garbro-cli`。打包脚本会挂载 DMG、解压命令行工具，校验签名并运行两个包中的引擎。通过后，发行包和 SHA-256 校验文件写入 `dist/release/`。

[回归测试](Tests/)使用合成样本，逐字节比对 XP3、ZIP、RPA、NSA、SAR、YPF 和两种 Leaf PAK 资源包打包前后的文件内容，并逐像素检查 TIM、TIM2、KTX 和 YDG 的解码结果。[兼容性测试](docs/search-and-mcp.md#compatibility-checks)还可将提取结果与 Windows 版 GARbro 导出的原始文件逐一对照。

macOS 版源码位于 [MacApp](MacApp/) 和 [MacEngine](MacEngine/)。[原版图形界面](GUI/)和 `GARbro.sln` 用于 Windows 版构建。

## 问题反馈

[提交问题](https://github.com/diyuwajueji1/GARbro-macOS/issues)时，请注明游戏名称、资源包扩展名、macOS 和 GARbro 版本、复现步骤及报错信息。如已在 Windows 原版上测试，请一并说明结果。请勿上传游戏资源、密码或含个人路径的日志。

## 许可与致谢

macOS 版基于 [GARbro `b09ee457`](https://github.com/morkt/GARbro/tree/b09ee4570ccb1daf6ac56710ee8934dc0b8baeb0)（© 2014–2020 morkt），采用 [GNU GPL 第 2 版](LICENSE)（`GPL-2.0-only`）。详见[上游 MIT 许可声明](LICENSE-UPSTREAM-MIT)、[第三方声明](THIRD_PARTY_NOTICES.md)及[原版翻译者名单](README.md#license-and-credits)。

代码页初始化和 Unity SpVM 索引读取采用了 [crskycode 的 .NET 10 分支](https://github.com/crskycode/GARbro/tree/5a802fcd16cc418e750031b8decaa5c743e8886e)中的实现。
