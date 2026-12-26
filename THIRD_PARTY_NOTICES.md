# Third-Party Notices

This repository (`GARbro-macOS`) is a native macOS port derived from [morkt/GARbro](https://github.com/morkt/GARbro).

Because upstream `morkt/GARbro` compiles source files explicitly licensed under the **GNU General Public License, version 2 only** (`GPL-2.0-only`), the combined work and macOS distributions of this repository are licensed under **GPL-2.0-only** (see [LICENSE](LICENSE)). All original copyright headers and permissive notices from upstream files are preserved intact.

## Upstream Project

- **morkt/GARbro** (commit `b09ee4570ccb1daf6ac56710ee8934dc0b8baeb0`)
  - Copyright (c) 2014–2020 morkt
  - Original repository license: MIT License (preserved verbatim in [LICENSE-UPSTREAM-MIT](LICENSE-UPSTREAM-MIT))
  - URL: <https://github.com/morkt/GARbro>

- [nanami5270/GARbro-Mod at `e5de6d7c`](https://github.com/nanami5270/GARbro-Mod/tree/e5de6d7ce057dae3ad81eacb11824d8df3144656), also published by [crskycode/GARbro](https://github.com/crskycode/GARbro/tree/e5de6d7ce057dae3ad81eacb11824d8df3144656). Selected archive readers, writers, image codecs and supporting routines retain their upstream notices. The repository's [MIT license](https://github.com/nanami5270/GARbro-Mod/blob/e5de6d7ce057dae3ad81eacb11824d8df3144656/LICENSE) is reproduced in [LICENSE-UPSTREAM-MIT](LICENSE-UPSTREAM-MIT).
- [crskycode/GARbro .NET 10 migration at `5a802fcd`](https://github.com/crskycode/GARbro/tree/5a802fcd16cc418e750031b8decaa5c743e8886e). Code page initialization and the Unity SpVM index reader use this revision. The macOS build retains its own scheme database reader.

## Upstream Third-Party Source Components

The following third-party components exist inside the upstream GARbro source tree and retain their original file-level notices:

| Path | License | Attribution / Notes |
| --- | --- | --- |
| `ArcFormats/Kid/ImageKLZ.cs` | MIT | Adapted from [PS2-Visual-Novel-Tool](https://github.com/punk7890/PS2-Visual-Novel-Tool/tree/ac5602fbf13d15ce1bfaa27dc2263373cfebc0e5), [© 2024 punk7890](LICENSES/punk7890.txt). |
| `ArcFormats/Enigma/ApultraDecoder.cs` | Zlib | C# adaptation of [apultra expand.c](https://github.com/emmanuel-marty/apultra/blob/8f340057d7402c10da3d9c76c599f9ab83b8a22d/src/expand.c), © 2019 Emmanuel Marty. Supports independent blocks in standalone EVB files. |
| `ArcFormats/Entergram/QuickLZ.cs` | GPL-2.0-only (chosen from GPL versions 1, 2 and 3) | Adapted from [QuickLZ 1.5.0 for C#](https://github.com/robottwo/quicklz/blob/29e9d46fe39e052220626f321814545468f1d8b5/csharp/QuickLZ.cs), © 2006–2011 Lasse Mikkel Reinhold. Non-streaming levels 1 and 3. |
| `ArcFormats/Blowfish.cs`, `ArcFormats/aNCHOR/Blowfish.cs` | **GPL-2.0-only** | Copyright (c) 2007 Novell, Inc. (Author: Russ Young; based on Bruce Schneier's Blowfish algorithm). Triggers `GPL-2.0-only` for the combined work. |
| `ArcFormats/DxLib/HuffmanDecoder.cs` | MIT | Copyright (C) 2017 morkt, Copyright (C) 2024 MrSoup678 (based on `Huffman.cpp` by Takumi Yamada). |
| `ArcFormats/KogadoCocotte.cs` | **GPL-2.0** | Original code by juicy.gt (`あんたいとるどどきゅめんと`), C# port by mørkt. |
| `ArcFormats/Camellia.cs` | BSD-2-Clause | Copyright (c) 2006 NTT (Nippon Telegraph and Telephone Corporation). |
| `ArcFormats/AZSys/FastMersenneTwister.cs` | BSD-3-Clause | Copyright (C) 2006–2013 Mutsuo Saito, Makoto Matsumoto, Hiroshima University, and The University of Tokyo. |
| `ArcFormats/MersenneTwister.cs`, `ArcFormats/Qlie/QlieMersenneTwister.cs` | BSD-3-Clause | Copyright (C) 1997 Makoto Matsumoto and Takuji Nishimura. |
| `ArcFormats/WebP/*` | BSD-3-Clause | Copyright (c) 2010, Google Inc. |
| `ArcFormats/Lz4Stream.cs` | BSD-2-Clause | Copyright (C) 2011–2016 Yann Collet. |
| `ArcFormats/Lzma/*` | Public Domain | LZMA SDK by Igor Pavlov. |
| `ArcFormats/Unity/Vorbis.cs` | BSD-3-Clause | Copyright (c) 2002–2008 Xiph.org Foundation. |
| `ArcFormats/Unity/Bc7Decoder.cs` | MIT | Copyright (c) 2020 Richard Geldreich, Jr.; C# port Copyright (C) 2022 morkt. |
| `ArcFormats/Unity/AudioFSB5.cs` | MIT | Copyright (c) 2016 Simon Pinfold. |
| `ArcFormats/Unity/Asset.cs` | MIT | Copyright (c) Jerome Leclanche (UnityPack). |
| `ArcFormats/KiriKiri/ImageTLG.cs` | Permissive / Kirikiri | Copyright (C) 2000–2005 W.Dee and contributors. |
| `ArcFormats/Entis/EriReader.cs`, `ErisaMatrix.cs`, `MioDecoder.cs` | Upstream C# port | Based on ERISA-Library, Copyright (C) 2000–2007 Leshade Entis, Entis-soft; C# port by morkt. |
| `GameRes/Checksum.cs` | zlib License | Copyright (C) 1995–2013 Jean-loup Gailly and Mark Adler. |
| `Experimental/Artemis/*` (GPPG / GPLEX generated parser) | BSD-style (QUT) | Copyright (c) 2005–2014 Wayne Kelly, John Gough, Queensland University of Technology. |

## Scheme Database (`ArcFormats/Resources/Formats.dat`)

- The packaged `GameData/Formats.dat` is an unmodified copy of [GARbro-Mod `e5de6d7c`](https://github.com/nanami5270/GARbro-Mod/blob/e5de6d7ce057dae3ad81eacb11824d8df3144656/ArcFormats/Resources/Formats.dat). See the [upstream MIT notice](LICENSE-UPSTREAM-MIT). The original and Mod databases both report revision 148.
- SHA-256 `2f02de85781fc0f6457bfd120e3d203bcb91a0c457a6240b80cd6453d6904abf`
- The macOS reader uses `System.Formats.Nrbf` with a type allowlist. `BinaryFormatter` remains disabled. The optional `.lst` filename tables are separate resources and are not included.

## Managed (.NET) dependencies

The app includes license texts in `Contents/Resources/engine/Licenses`. The CLI archive contains the same `Licenses` folder. The build combines [stored notices](LICENSES/) with the license files from the restored runtime and NuGet packages. See the published `garbro-cli.deps.json` for versions.

| Package | License | Purpose |
| --- | --- | --- |
| `.NET 10` Runtime & BCL (`System.ComponentModel.Composition`, `System.Configuration.ConfigurationManager`, `System.Text.Encoding.CodePages`, `System.Formats.Nrbf`, `System.Drawing.Primitives`) | MIT | Core runtime, MEF plugin composition, CP932/CP936/CP950 codepages, safe NRBF reading |
| `ICSharpCode.SharpZipLib` | MIT | ZIP, ZLib, BZip2, Deflate archive/stream compression |
| [BCnEncoder.Net](LICENSES/BCnEncoder.Net.txt) (2.3.0) | MIT | KTX texture decoding |
| [CommunityToolkit.HighPerformance](LICENSES/CommunityToolkit.HighPerformance.txt) (8.4.2) | MIT | Binary data access and texture decoding |
| [K4os.Compression.LZ4](LICENSES/K4os.Compression.LZ4.txt) (1.3.10) | MIT | LZ4 decompression, based on Yann Collet's [LZ4](LICENSES/Upstream-components.txt) |
| `NVorbis` | MIT | Ogg Vorbis audio decoding |
| `OggVorbisEncoder` (1.2.2) | MIT | Ogg Vorbis audio encoding, © 2016 Steve Lillis |
| `NAudio.Core` | MIT | Cross-platform WAV/AIFF header & stream parsing |
| `NLayer` | MIT | Pure C# MPEG Layer 1/2/3 (MP3) decoding |
| `Concentus` (1.1.7) | BSD-3-Clause | Opus decoding (`ArcExtra`) |
| `Concentus.Oggfile` (1.0.4) | MIT | Ogg container support for Opus |
| `ZstdSharp.Port` (0.8.5) | MIT | Pure C# Zstandard decompression for NeXAS PAC and SakanaGL archives |

### Omitted Windows-Only Upstream Experimental Handlers

- `Experimental/Cabinet/ArcCAB.cs`: Relies on Windows-native `cabinet.dll` via `Microsoft.Deployment.Compression.Cab`; omitted in `Experimental/Experimental.Mac.csproj`.
- `Experimental/CellWorks/ArcDB.cs`: Relies on `System.Data.SQLite` Windows CryptoAPI/SEE encrypted database support (`SetPassword`); omitted in `Experimental/Experimental.Mac.csproj`.
- `Experimental/WebP/ImageWEBP.cs`: Ported to macOS native `ImageIO` (`public.webp`), removing the bundled Windows `libwebp.dll` binary dependency.

## Native macOS Frameworks & External Tools

- **Apple System Frameworks** (`SwiftUI`, `AppKit`, `CoreGraphics`, `ImageIO`, `CoreFoundation`, `AVFoundation`, `AudioToolbox`, `UniformTypeIdentifiers`): Dynamically linked standard operating system components covered by the **GPLv2 Section 3 system library exception**.
- **FFmpeg is NOT bundled**: This project does not ship or statically link FFmpeg binaries in `.app` or CLI distributions to avoid build-configuration-dependent license conflicts. WMA decoding uses an optional FFmpeg executable supplied by the user.
