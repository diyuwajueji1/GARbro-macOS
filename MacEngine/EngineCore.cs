// GARbro-macOS - Shared GARbro Engine Core (FormatCatalog, VFS, Preview, Extract, Convert, Create)
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GameRes;
using GameRes.MacCompat.Imaging;
using GameRes.MacCompat.Parameters;

namespace GARbro.MacEngine
{
    public sealed class EngineStatusInfo
    {
        public int ArchiveFormats { get; set; }
        public int ImageFormats { get; set; }
        public int AudioFormats { get; set; }
        public int ScriptFormats { get; set; }
        public int WritableArchiveFormats { get; set; }
        public int WritableImageFormats { get; set; }
        public int SchemeVersion { get; set; }
        public bool SchemeLoaded { get; set; }
        public string SchemeError { get; set; }
        public string[] ImageIOReadTypes { get; set; }
        public string[] ImageIOWriteTypes { get; set; }
    }

    public sealed class EntryInfoDto
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string Type { get; set; }
        public long Offset { get; set; }
        public uint Size { get; set; }
        public uint UnpackedSize { get; set; }
        public bool IsPacked { get; set; }
        public bool IsDirectory { get; set; }
        public string Extension { get; set; }
    }

    public sealed class BreadcrumbDto
    {
        public string Label { get; set; }
        public string Path { get; set; }
        public bool IsVirtual { get; set; }
        public int Depth { get; set; }
    }

    public sealed class DirectoryListingDto
    {
        public string CurrentPath { get; set; }
        public bool IsVirtual { get; set; }
        public string ArchiveTag { get; set; }
        public string ArchiveDescription { get; set; }
        public List<BreadcrumbDto> Breadcrumbs { get; set; } = new List<BreadcrumbDto>();
        public List<EntryInfoDto> Entries { get; set; } = new List<EntryInfoDto>();
    }

    public sealed class PreviewResultDto
    {
        public string Kind { get; set; } // "image" | "audio" | "text" | "binary" | "directory" | "error"
        public string Name { get; set; }
        public string FormatTag { get; set; }
        public string FormatDescription { get; set; }
        public long Size { get; set; }
        public string FilePath { get; set; } // temp file path for image/audio (no base64)
        // Image metadata
        public uint? Width { get; set; }
        public uint? Height { get; set; }
        public int? Bpp { get; set; }
        public int? OffsetX { get; set; }
        public int? OffsetY { get; set; }
        public string PixelFormat { get; set; }
        // Audio metadata
        public string SourceFormat { get; set; }
        public uint? SampleRate { get; set; }
        public ushort? Channels { get; set; }
        public ushort? BitsPerSample { get; set; }
        public int? Bitrate { get; set; }
        public double? DurationSeconds { get; set; }
        // Text / Hex preview
        public string Encoding { get; set; }
        public string TextContent { get; set; }
        public string HexDump { get; set; }
        public bool Truncated { get; set; }
        public string Error { get; set; }
    }

    public sealed class FormatInfoDto
    {
        public string Tag { get; set; }
        public string Description { get; set; }
        public string Type { get; set; }
        public bool CanWrite { get; set; }
        public string[] Extensions { get; set; }
        public string[] Signatures { get; set; }
    }

    public sealed class SettingInfoDto
    {
        public string FormatTag { get; set; }
        public string Name { get; set; }
        public string Text { get; set; }
        public string Description { get; set; }
        public string ValueType { get; set; }
        public string Value { get; set; }
        public int? Min { get; set; }
        public int? Max { get; set; }
        public string[] Choices { get; set; }
    }

    public sealed class ExtractOptionsDto
    {
        public string OutputDirectory { get; set; }
        public List<string> EntryNames { get; set; }
        public string ConvertImageFormat { get; set; } // e.g. "PNG", "BMP", "TGA", "JPEG", "TIFF", or null/empty for raw
        public string ConvertAudioFormat { get; set; } // e.g. "WAV", or null/empty for raw
        public bool PreserveStructure { get; set; } = true;
        public bool Overwrite { get; set; } = true;
    }

    public sealed class ExtractSummaryDto
    {
        public int Extracted { get; set; }
        public int Skipped { get; set; }
        public int Failed { get; set; }
        public bool Canceled { get; set; }
        public string OutputDirectory { get; set; }
        public List<string> Errors { get; set; } = new List<string>();
    }

    public sealed class EngineCore : IDisposable
    {
        private readonly string m_cacheDir;
        private readonly Queue<string> m_cacheOrder = new Queue<string>();
        private const int MaxCachedFiles = 96;

        public EngineStatusInfo Status { get; private set; }
        public Func<IResource, ParameterFormDescriptor, Dictionary<string, string>> InteractiveParameterHandler { get; set; }
        public Dictionary<string, string> PresetParameters { get; set; }

        public EngineCore()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            m_cacheDir = Path.Combine(Path.GetTempPath(), $"garbro-cache-{Environment.ProcessId}");
            Directory.CreateDirectory(m_cacheDir);

            // Ensure core plugin assembly is present; MEF DirectoryCatalog discovers Arc*.dll
            _ = typeof(GameRes.Formats.KiriKiri.Xp3Opener);

            var catalog = FormatCatalog.Instance;
            catalog.ParametersRequest += OnParametersRequest;

            bool schemeLoaded = false;
            string schemeErr = null;
            string schemeFile = Path.Combine(catalog.DataDirectory, "Formats.dat");
            if (!File.Exists(schemeFile))
                schemeFile = Path.Combine(AppContext.BaseDirectory, "GameData", "Formats.dat");
            if (!File.Exists(schemeFile))
                schemeFile = Path.Combine(AppContext.BaseDirectory, "Formats.dat");

            if (File.Exists(schemeFile))
            {
                try
                {
                    using var fs = File.OpenRead(schemeFile);
                    catalog.DeserializeScheme(fs);
                    schemeLoaded = true;
                }
                catch (Exception ex)
                {
                    schemeErr = ex.Message;
                }
            }
            else
            {
                schemeErr = $"Formats.dat not found at {schemeFile}";
            }

            Status = new EngineStatusInfo
            {
                ArchiveFormats = catalog.ArcFormats.Count(),
                ImageFormats = catalog.ImageFormats.Count(),
                AudioFormats = catalog.AudioFormats.Count(),
                ScriptFormats = catalog.ScriptFormats.Count(),
                WritableArchiveFormats = catalog.ArcFormats.Count(f => f.CanWrite),
                WritableImageFormats = catalog.ImageFormats.Count(f => f.CanWrite),
                SchemeVersion = catalog.CurrentSchemeVersion,
                SchemeLoaded = schemeLoaded,
                SchemeError = schemeErr,
                ImageIOReadTypes = ImageIOBridge.SupportedReadTypes.OrderBy(x => x).ToArray(),
                ImageIOWriteTypes = ImageIOBridge.SupportedWriteTypes.OrderBy(x => x).ToArray(),
            };
        }

        private void OnParametersRequest(object sender, ParametersRequestEventArgs e)
        {
            if (sender is not IResource res)
                return;

            var widget = res.GetAccessWidget();
            if (widget is IParameterFormProvider provider)
            {
                var form = provider.DescribeForm(res.Tag, e.Notice, isCreation: false);
                Dictionary<string, string> values = null;

                if (PresetParameters != null && PresetParameters.Count > 0)
                {
                    values = new Dictionary<string, string>(PresetParameters, StringComparer.OrdinalIgnoreCase);
                }
                else if (InteractiveParameterHandler != null)
                {
                    values = InteractiveParameterHandler(res, form);
                    if (values == null)
                    {
                        e.InputResult = false;
                        return;
                    }
                }
                else
                {
                    // Non-interactive fallback: use defaults if no handler registered
                    e.Options = res.GetDefaultOptions();
                    e.InputResult = true;
                    return;
                }

                provider.ApplyValues(values);
                e.Options = res.GetOptions(widget);
                e.InputResult = true;
                return;
            }

            e.Options = res.GetDefaultOptions();
            e.InputResult = true;
        }

        public List<FormatInfoDto> ListFormats(string typeFilter = null, bool writableOnly = false, string search = null)
        {
            IEnumerable<IResource> list = FormatCatalog.Instance.Formats;
            if (!string.IsNullOrWhiteSpace(typeFilter))
                list = list.Where(f => string.Equals(f.Type, typeFilter, StringComparison.OrdinalIgnoreCase));
            if (writableOnly)
                list = list.Where(f => f.CanWrite);
            if (!string.IsNullOrWhiteSpace(search))
            {
                string q = search.Trim();
                list = list.Where(f =>
                    (f.Tag?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (f.Description?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (f.Extensions?.Any(ext => ext.Contains(q, StringComparison.OrdinalIgnoreCase)) ?? false));
            }
            return list.Select(f => new FormatInfoDto
            {
                Tag = f.Tag,
                Description = f.Description,
                Type = f.Type,
                CanWrite = f.CanWrite,
                Extensions = f.Extensions?.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? Array.Empty<string>(),
                Signatures = f.Signatures?.Where(s => s != 0).Select(s => $"0x{s:X8}").Distinct().ToArray() ?? Array.Empty<string>(),
            }).ToList();
        }

        public List<SettingInfoDto> GetSettings()
        {
            var result = new List<SettingInfoDto>();
            foreach (var fmt in FormatCatalog.Instance.Formats)
            {
                if (fmt.Settings == null) continue;
                foreach (var s in fmt.Settings)
                {
                    var val = s.Value;
                    var dto = new SettingInfoDto
                    {
                        FormatTag = fmt.Tag,
                        Name = s.Name,
                        Text = s.Text,
                        Description = s.Description,
                        ValueType = val?.GetType().Name ?? "String",
                        Value = val?.ToString() ?? "",
                    };
                    if (s is FixedGaugeSetting gauge)
                    {
                        dto.Min = gauge.Min;
                        dto.Max = gauge.Max;
                    }
                    else if (s is FixedSetSetting fixedSet && fixedSet.ValuesSet != null)
                    {
                        var choices = new List<string>();
                        foreach (var item in fixedSet.ValuesSet)
                            choices.Add(item?.ToString() ?? "");
                        dto.Choices = choices.ToArray();
                    }
                    result.Add(dto);
                }
            }
            return result;
        }

        public bool SetSetting(string name, string rawValue)
        {
            foreach (var fmt in FormatCatalog.Instance.Formats)
            {
                if (fmt.Settings == null) continue;
                foreach (var s in fmt.Settings)
                {
                    if (!string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var cur = s.Value;
                    if (cur is bool && bool.TryParse(rawValue, out bool bv)) { s.Value = bv; return true; }
                    if (cur is int && int.TryParse(rawValue, out int iv)) { s.Value = iv; return true; }
                    if (cur is uint && uint.TryParse(rawValue, out uint uv)) { s.Value = uv; return true; }
                    s.Value = rawValue;
                    return true;
                }
            }
            return false;
        }

        public ParameterFormDescriptor GetCreationForm(string formatTag)
        {
            var fmt = FormatCatalog.Instance.ArcFormats.FirstOrDefault(f =>
                string.Equals(f.Tag, formatTag, StringComparison.OrdinalIgnoreCase) && f.CanWrite);
            if (fmt == null)
                throw new ArgumentException($"Writable archive format '{formatTag}' not found.");
            var widget = fmt.GetCreationWidget();
            if (widget is IParameterFormProvider provider)
                return provider.DescribeForm(fmt.Tag, null, isCreation: true);
            return new ParameterFormDescriptor
            {
                FormatTag = fmt.Tag,
                Title = $"Create {fmt.Tag} Archive",
                IsCreation = true,
            };
        }

        // ---------------------------------------------------------------------
        // VFS Navigation (Serialized by caller in RPC mode)
        // ---------------------------------------------------------------------

        public DirectoryListingDto NavigateToPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            path = Path.GetFullPath(path);

            // Reset VFS back to physical root cleanly
            ResetToPhysical();

            if (Directory.Exists(path))
            {
                VFS.Top.CurrentDirectory = path;
                return GetCurrentListing();
            }

            if (File.Exists(path))
            {
                string parent = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(parent))
                    VFS.Top.CurrentDirectory = parent;
                VFS.ChDir(path);
                return GetCurrentListing();
            }

            throw new FileNotFoundException($"Path not found: {path}", path);
        }

        public DirectoryListingDto EnterEntry(string entryName)
        {
            if (string.IsNullOrEmpty(entryName))
                throw new ArgumentException("Entry name is required.");

            if (entryName == "..")
                return GoUp();

            if (!VFS.IsVirtual && Directory.Exists(entryName))
            {
                VFS.Top.CurrentDirectory = entryName;
                return GetCurrentListing();
            }

            var entry = VFS.FindFile(entryName);
            VFS.ChDir(entry);
            return GetCurrentListing();
        }

        public DirectoryListingDto GoUp()
        {
            if (VFS.IsVirtual)
            {
                VFS.ChDir(new SubDirEntry(".."));
                return GetCurrentListing();
            }
            else
            {
                string cur = VFS.Top.CurrentDirectory;
                var parent = Directory.GetParent(cur);
                if (parent != null)
                    VFS.Top.CurrentDirectory = parent.FullName;
                return GetCurrentListing();
            }
        }

        public DirectoryListingDto PopToDepth(int depth)
        {
            if (depth <= 0)
            {
                ResetToPhysical();
                return GetCurrentListing();
            }
            while (VFS.Count > depth + 1)
            {
                VFS.ChDir(new SubDirEntry(".."));
                if (VFS.IsVirtual && !string.IsNullOrEmpty(VFS.Top.CurrentDirectory))
                    VFS.Top.CurrentDirectory = "";
            }
            return GetCurrentListing();
        }

        public void ResetToPhysical()
        {
            while (VFS.IsVirtual)
            {
                if (!string.IsNullOrEmpty(VFS.Top.CurrentDirectory))
                    VFS.Top.CurrentDirectory = "";
                VFS.ChDir(new SubDirEntry(".."));
            }
            VFS.Flush();
        }

        public DirectoryListingDto GetCurrentListing()
        {
            var fullPath = VFS.FullPath.ToArray();
            var listing = new DirectoryListingDto
            {
                CurrentPath = FormatDisplayPath(fullPath),
                IsVirtual = VFS.IsVirtual,
                ArchiveTag = VFS.CurrentArchive?.Tag,
                ArchiveDescription = VFS.CurrentArchive?.Description,
            };

            // Build breadcrumbs
            if (!VFS.IsVirtual)
            {
                string cur = VFS.Top.CurrentDirectory;
                listing.Breadcrumbs.Add(new BreadcrumbDto
                {
                    Label = Path.GetFileName(cur.TrimEnd('/')) is { Length: > 0 } n ? n : "/",
                    Path = cur,
                    IsVirtual = false,
                    Depth = 0,
                });
            }
            else
            {
                // fullPath = [arc1_full_path, nested_arc2_name, ..., current_subdir_inside_top_arc]
                string firstArc = fullPath[0];
                string hostDir = Path.GetDirectoryName(firstArc) ?? "/";
                listing.Breadcrumbs.Add(new BreadcrumbDto
                {
                    Label = Path.GetFileName(hostDir.TrimEnd('/')) is { Length: > 0 } hd ? hd : "/",
                    Path = hostDir,
                    IsVirtual = false,
                    Depth = 0,
                });
                for (int i = 0; i < fullPath.Length - 1; i++)
                {
                    listing.Breadcrumbs.Add(new BreadcrumbDto
                    {
                        Label = Path.GetFileName(fullPath[i].Replace('\\', '/')),
                        Path = fullPath[i],
                        IsVirtual = true,
                        Depth = i + 1,
                    });
                }
                string sub = fullPath[fullPath.Length - 1];
                if (!string.IsNullOrEmpty(sub))
                {
                    listing.Breadcrumbs.Add(new BreadcrumbDto
                    {
                        Label = sub.Replace('\\', '/'),
                        Path = sub,
                        IsVirtual = true,
                        Depth = fullPath.Length,
                    });
                }
            }

            foreach (var entry in VFS.GetFiles())
            {
                bool isDir = entry is SubDirEntry;
                string normName = entry.Name;
                string displayName = GetDisplayName(normName, VFS.IsVirtual ? VFS.Top.CurrentDirectory : VFS.Top.CurrentDirectory);
                if (!VFS.IsVirtual && displayName.StartsWith(".", StringComparison.Ordinal) && displayName != "..")
                    continue; // hide macOS dotfiles (.DS_Store, etc.) in physical browser

                var dto = new EntryInfoDto
                {
                    Name = entry.Name,
                    DisplayName = displayName,
                    Type = isDir ? "directory" : (string.IsNullOrEmpty(entry.Type) ? GuessType(entry.Name) : entry.Type),
                    Offset = entry.Offset,
                    Size = entry.Size,
                    UnpackedSize = entry is PackedEntry pe ? pe.UnpackedSize : entry.Size,
                    IsPacked = entry is PackedEntry pe2 && pe2.IsPacked,
                    IsDirectory = isDir,
                    Extension = isDir ? "" : Path.GetExtension(entry.Name.Replace('\\', '/')).TrimStart('.').ToLowerInvariant(),
                };
                listing.Entries.Add(dto);
            }

            listing.Entries = listing.Entries
                .OrderByDescending(e => e.IsDirectory)
                .ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return listing;
        }

        private static string FormatDisplayPath(string[] fullPath)
        {
            if (fullPath == null || fullPath.Length == 0) return "";
            if (fullPath.Length == 1) return fullPath[0];
            var parts = fullPath.Where(p => !string.IsNullOrEmpty(p));
            return string.Join(" › ", parts);
        }

        private static string GetDisplayName(string entryName, string currentDir)
        {
            string norm = entryName.Replace('\\', '/').TrimEnd('/');
            int slash = norm.LastIndexOf('/');
            return slash >= 0 ? norm.Substring(slash + 1) : norm;
        }

        private static string GuessType(string name)
        {
            string ext = Path.GetExtension(name.Replace('\\', '/')).TrimStart('.').ToLowerInvariant();
            if (ext is "txt" or "ks" or "tjs" or "scn" or "ini" or "json" or "xml" or "lua" or "py" or "csv" or "asd" or "cfg" or "log" or "md" or "yaml" or "yml")
                return "script";
            if (ext is "png" or "jpg" or "jpeg" or "bmp" or "tga" or "tif" or "tiff" or "gif" or "webp" or "psd")
                return "image";
            if (ext is "wav" or "ogg" or "mp3" or "aiff" or "aif" or "flac" or "opus" or "m4a")
                return "audio";
            return "";
        }

        // ---------------------------------------------------------------------
        // Preview (Writes decoded image/audio to temp cache file; NO Base64!)
        // ---------------------------------------------------------------------

        public PreviewResultDto PreviewEntry(string entryName, string textEncoding = "shift-jis", CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Entry entry = VFS.FindFile(entryName);
            if (entry is SubDirEntry)
            {
                return new PreviewResultDto { Kind = "directory", Name = entry.Name };
            }

            string ext = Path.GetExtension(entry.Name.Replace('\\', '/')).TrimStart('.').ToLowerInvariant();
            string effectiveType = string.IsNullOrEmpty(entry.Type) ? GuessType(entry.Name) : entry.Type;

            // 1. Try Image decoding first if image type or recognized by GARbro ImageFormat
            if (effectiveType == "image" || string.IsNullOrEmpty(effectiveType))
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    using var decoder = VFS.OpenImage(entry);
                    if (decoder != null)
                    {
                        ct.ThrowIfCancellationRequested();
                        var imageData = decoder.Image;
                        if (imageData != null && imageData.Bitmap != null)
                        {
                            string pngPath = AllocateCacheFile(entry.Name, ".png");
                            using (var outFs = File.Create(pngPath))
                                ImageFormat.Png.Write(outFs, imageData);

                            return new PreviewResultDto
                            {
                                Kind = "image",
                                Name = entry.Name,
                                FormatTag = decoder.SourceFormat?.Tag ?? ext.ToUpperInvariant(),
                                FormatDescription = decoder.SourceFormat?.Description ?? "Image",
                                Size = entry.Size,
                                FilePath = pngPath,
                                Width = imageData.Width,
                                Height = imageData.Height,
                                Bpp = imageData.BPP,
                                OffsetX = imageData.OffsetX,
                                OffsetY = imageData.OffsetY,
                                PixelFormat = imageData.Bitmap.Format.ToString(),
                            };
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    // Fall through to audio/text/binary inspection
                }
            }

            // 2. Try Audio decoding via GARbro AudioFormat -> playable WAV file in cache
            if (effectiveType == "audio" || ext is "wav" or "ogg" or "mp3" or "aif" or "aiff" or "opus" or "adp" or "pcm" or "koe" or "vaw" or "owp" or "at3" or "bgm")
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    using var bin = VFS.OpenBinaryStream(entry);
                    using var sound = AudioFormat.Read(bin);
                    if (sound != null)
                    {
                        ct.ThrowIfCancellationRequested();
                        string wavPath = AllocateCacheFile(entry.Name, ".wav");
                        using (var outFs = File.Create(wavPath))
                            AudioFormat.Wav.Write(sound, outFs);

                        double duration = sound.Format.AverageBytesPerSecond > 0
                            ? (double)sound.PcmSize / sound.Format.AverageBytesPerSecond
                            : 0.0;

                        return new PreviewResultDto
                        {
                            Kind = "audio",
                            Name = entry.Name,
                            FormatTag = sound.SourceFormat?.ToUpperInvariant() ?? ext.ToUpperInvariant(),
                            FormatDescription = $"{sound.SourceFormat} audio",
                            Size = entry.Size,
                            FilePath = wavPath,
                            SourceFormat = sound.SourceFormat,
                            SampleRate = sound.Format.SamplesPerSecond,
                            Channels = sound.Format.Channels,
                            BitsPerSample = sound.Format.BitsPerSample,
                            Bitrate = sound.SourceBitrate,
                            DurationSeconds = duration,
                        };
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    // Fall through to text/hex preview
                }
            }

            // 3. Text / Script + Hex Dump preview
            ct.ThrowIfCancellationRequested();
            const int MaxTextBytes = 512 * 1024;
            const int MaxHexBytes = 16 * 1024;
            byte[] sample;
            long totalLen = entry.Size;
            bool truncated = false;

            using (var stream = VFS.OpenStream(entry))
            {
                if (stream.CanSeek) totalLen = stream.Length;
                int toRead = (int)Math.Min(MaxTextBytes, totalLen > 0 ? totalLen : MaxTextBytes);
                sample = new byte[toRead];
                int got = 0;
                while (got < toRead)
                {
                    int n = stream.Read(sample, got, toRead - got);
                    if (n <= 0) break;
                    got += n;
                }
                if (got < sample.Length)
                    Array.Resize(ref sample, got);
                truncated = totalLen > sample.Length;
            }

            Encoding enc = ResolveEncoding(textEncoding, sample, out string resolvedEncName);
            bool looksText = effectiveType == "script" || IsLikelyText(sample, enc);
            string textContent = enc.GetString(sample);
            string hexDump = BuildHexDump(sample, Math.Min(sample.Length, MaxHexBytes));

            return new PreviewResultDto
            {
                Kind = looksText ? "text" : "binary",
                Name = entry.Name,
                FormatTag = ext.ToUpperInvariant(),
                FormatDescription = looksText ? "Text / Script" : "Binary Data",
                Size = totalLen,
                Encoding = resolvedEncName,
                TextContent = textContent,
                HexDump = hexDump,
                Truncated = truncated,
            };
        }

        private string AllocateCacheFile(string entryName, string extension)
        {
            string key = $"{VFS.IsVirtual}|{string.Join("/", VFS.FullPath)}|{entryName}|{extension}";
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).Substring(0, 16).ToLowerInvariant();
            string path = Path.Combine(m_cacheDir, hash + extension);

            if (!m_cacheOrder.Contains(path))
            {
                m_cacheOrder.Enqueue(path);
                while (m_cacheOrder.Count > MaxCachedFiles)
                {
                    string oldest = m_cacheOrder.Dequeue();
                    try { if (File.Exists(oldest)) File.Delete(oldest); } catch { }
                }
            }
            return path;
        }

        private static Encoding ResolveEncoding(string requested, byte[] sample, out string resolvedName)
        {
            string req = (requested ?? "auto").Trim().ToLowerInvariant();
            if (req == "auto")
            {
                if (sample.Length >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF)
                { resolvedName = "utf-8"; return Encoding.UTF8; }
                if (sample.Length >= 2 && sample[0] == 0xFF && sample[1] == 0xFE)
                { resolvedName = "utf-16le"; return Encoding.Unicode; }
                if (sample.Length >= 2 && sample[0] == 0xFE && sample[1] == 0xFF)
                { resolvedName = "utf-16be"; return Encoding.BigEndianUnicode; }

                // Try strict UTF-8 first; fallback to Shift-JIS (CP932) for Japanese visual novel scripts
                try
                {
                    var utf8Strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
                    utf8Strict.GetString(sample);
                    resolvedName = "utf-8";
                    return Encoding.UTF8;
                }
                catch
                {
                    resolvedName = "shift-jis";
                    return Encoding.GetEncoding(932);
                }
            }

            switch (req)
            {
                case "utf-8": case "utf8": resolvedName = "utf-8"; return Encoding.UTF8;
                case "utf-16": case "utf-16le": case "utf16": resolvedName = "utf-16le"; return Encoding.Unicode;
                case "utf-16be": resolvedName = "utf-16be"; return Encoding.BigEndianUnicode;
                case "shift-jis": case "shift_jis": case "sjis": case "cp932": resolvedName = "shift-jis"; return Encoding.GetEncoding(932);
                case "gbk": case "gb2312": case "cp936": resolvedName = "gbk"; return Encoding.GetEncoding(936);
                case "big5": case "cp950": resolvedName = "big5"; return Encoding.GetEncoding(950);
                case "euc-jp": resolvedName = "euc-jp"; return Encoding.GetEncoding(51932);
                case "euc-kr": case "cp949": resolvedName = "euc-kr"; return Encoding.GetEncoding(949);
                case "windows-1252": case "latin1": resolvedName = "windows-1252"; return Encoding.GetEncoding(1252);
                default:
                    resolvedName = req;
                    return Encoding.GetEncoding(req);
            }
        }

        private static bool IsLikelyText(byte[] data, Encoding enc)
        {
            if (data.Length == 0) return true;
            if (enc.CodePage == 1200 || enc.CodePage == 1201) return true;
            int check = Math.Min(data.Length, 4096);
            int bad = 0;
            for (int i = 0; i < check; i++)
            {
                byte b = data[i];
                if (b == 0) return false;
                if (b < 0x09 || (b > 0x0D && b < 0x20 && b != 0x1B))
                    bad++;
            }
            return bad * 20 < check; // < 5% control chars
        }

        private static string BuildHexDump(byte[] data, int length)
        {
            var sb = new StringBuilder(length * 4);
            for (int offset = 0; offset < length; offset += 16)
            {
                sb.Append($"{offset:X8}  ");
                int rowLen = Math.Min(16, length - offset);
                for (int i = 0; i < 16; i++)
                {
                    if (i == 8) sb.Append(' ');
                    if (i < rowLen) sb.Append($"{data[offset + i]:X2} ");
                    else sb.Append("   ");
                }
                sb.Append(" |");
                for (int i = 0; i < rowLen; i++)
                {
                    byte b = data[offset + i];
                    sb.Append(b >= 0x20 && b <= 0x7E ? (char)b : '.');
                }
                sb.AppendLine("|");
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------------
        // Extract (from current VFS archive or physical file)
        // ---------------------------------------------------------------------

        public ExtractSummaryDto ExtractFromCurrentVfs(
            ExtractOptionsDto opts,
            Action<int, int, string, string> onProgress = null,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(opts.OutputDirectory))
                throw new ArgumentException("Output directory is required.");

            string outDir = Path.GetFullPath(opts.OutputDirectory);
            Directory.CreateDirectory(outDir);

            ImageFormat targetImgFmt = null;
            if (!string.IsNullOrWhiteSpace(opts.ConvertImageFormat) &&
                !string.Equals(opts.ConvertImageFormat, "original", StringComparison.OrdinalIgnoreCase))
            {
                targetImgFmt = ImageFormat.FindByTag(opts.ConvertImageFormat.ToUpperInvariant());
                if (targetImgFmt == null || !targetImgFmt.CanWrite)
                    throw new ArgumentException($"Unsupported writable image format: {opts.ConvertImageFormat}");
            }

            bool convertAudioToWav = string.Equals(opts.ConvertAudioFormat, "WAV", StringComparison.OrdinalIgnoreCase);

            List<Entry> targets = ResolveExtractionTargets(opts.EntryNames);
            var summary = new ExtractSummaryDto { OutputDirectory = outDir };
            string prevCwd = Directory.GetCurrentDirectory();

            try
            {
                Directory.SetCurrentDirectory(outDir);
                for (int i = 0; i < targets.Count; i++)
                {
                    if (ct.IsCancellationRequested)
                    {
                        summary.Canceled = true;
                        break;
                    }
                    var entry = targets[i];
                    onProgress?.Invoke(i + 1, targets.Count, entry.Name, $"Extracting {entry.Name}");
                    try
                    {
                        string relPath = opts.PreserveStructure
                            ? entry.Name
                            : Path.GetFileName(entry.Name.Replace('\\', '/'));

                        bool wroteConverted = false;

                        // Image conversion
                        if (targetImgFmt != null && (entry.Type == "image" || string.IsNullOrEmpty(entry.Type)))
                        {
                            try
                            {
                                using var dec = VFS.OpenImage(entry);
                                if (dec?.Image?.Bitmap != null)
                                {
                                    string ext = targetImgFmt.Extensions.FirstOrDefault() ?? targetImgFmt.Tag.ToLowerInvariant();
                                    string outRel = Path.ChangeExtension(relPath, "." + ext);
                                    string outPath = PhysicalFileSystem.CreatePath(outRel);
                                    if (!opts.Overwrite && File.Exists(outPath))
                                    {
                                        summary.Skipped++;
                                    }
                                    else
                                    {
                                        using var outFs = File.Create(outPath);
                                        targetImgFmt.Write(outFs, dec.Image);
                                        summary.Extracted++;
                                    }
                                    wroteConverted = true;
                                }
                            }
                            catch (OperationCanceledException) { throw; }
                            catch { /* fall back to raw extraction */ }
                        }

                        // Audio conversion to WAV
                        if (!wroteConverted && convertAudioToWav && (entry.Type == "audio" || string.IsNullOrEmpty(entry.Type)))
                        {
                            try
                            {
                                using var bin = VFS.OpenBinaryStream(entry);
                                using var snd = AudioFormat.Read(bin);
                                if (snd != null)
                                {
                                    string outRel = Path.ChangeExtension(relPath, ".wav");
                                    string outPath = PhysicalFileSystem.CreatePath(outRel);
                                    if (!opts.Overwrite && File.Exists(outPath))
                                    {
                                        summary.Skipped++;
                                    }
                                    else
                                    {
                                        using var outFs = File.Create(outPath);
                                        AudioFormat.Wav.Write(snd, outFs);
                                        summary.Extracted++;
                                    }
                                    wroteConverted = true;
                                }
                            }
                            catch (OperationCanceledException) { throw; }
                            catch { /* fall back to raw extraction */ }
                        }

                        // Raw byte-exact extraction
                        if (!wroteConverted)
                        {
                            string outPath = PhysicalFileSystem.CreatePath(relPath);
                            if (!opts.Overwrite && File.Exists(outPath))
                            {
                                summary.Skipped++;
                            }
                            else
                            {
                                using var src = VFS.OpenStream(entry);
                                using var dst = File.Create(outPath);
                                src.CopyTo(dst);
                                summary.Extracted++;
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        summary.Canceled = true;
                        break;
                    }
                    catch (Exception ex)
                    {
                        summary.Failed++;
                        if (summary.Errors.Count < 50)
                            summary.Errors.Add($"{entry.Name}: {ex.Message}");
                    }
                }
            }
            finally
            {
                Directory.SetCurrentDirectory(prevCwd);
            }

            return summary;
        }

        private static List<Entry> ResolveExtractionTargets(List<string> entryNames)
        {
            if (entryNames == null || entryNames.Count == 0)
            {
                return VFS.Top.GetFilesRecursive().Where(e => e is not SubDirEntry).ToList();
            }

            var resolved = new List<Entry>();
            var treeFs = VFS.Top as TreeArchiveFileSystem;

            foreach (var name in entryNames)
            {
                if (name == "..") continue;
                var entry = VFS.FindFile(name);
                if (entry is SubDirEntry sub)
                {
                    if (treeFs != null)
                        resolved.AddRange(treeFs.GetFilesRecursive(new[] { sub }));
                }
                else
                {
                    resolved.Add(entry);
                }
            }
            return resolved;
        }

        // ---------------------------------------------------------------------
        // Convert single file (image or audio)
        // ---------------------------------------------------------------------

        public string ConvertFile(string inputPath, string outputPath, string targetFormatTag)
        {
            inputPath = Path.GetFullPath(inputPath);
            if (!File.Exists(inputPath))
                throw new FileNotFoundException("Input file not found.", inputPath);

            string tag = targetFormatTag.Trim().ToUpperInvariant();
            if (tag == "JPG") tag = "JPEG";
            if (tag == "TIF") tag = "TIFF";

            var imgFmt = ImageFormat.FindByTag(tag);
            if (imgFmt != null && imgFmt.CanWrite)
            {
                using var fs = File.OpenRead(inputPath);
                using var bin = new BinaryStream(fs, inputPath);
                var imgData = ImageFormat.Read(bin);
                if (imgData == null)
                    throw new InvalidFormatException($"Unrecognized image format: {inputPath}");

                string outDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
                if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                using var outFs = File.Create(outputPath);
                imgFmt.Write(outFs, imgData);
                return outputPath;
            }

            if (tag == "WAV")
            {
                using var fs = File.OpenRead(inputPath);
                using var bin = new BinaryStream(fs, inputPath);
                using var sound = AudioFormat.Read(bin);
                if (sound == null)
                    throw new InvalidFormatException($"Unrecognized audio format: {inputPath}");

                string outDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
                if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                using var outFs = File.Create(outputPath);
                AudioFormat.Wav.Write(sound, outFs);
                return outputPath;
            }

            throw new NotSupportedException($"Unsupported target conversion format: {targetFormatTag}. Supported: PNG, BMP, TGA, JPEG, TIFF, WAV.");
        }

        // ---------------------------------------------------------------------
        // Create / Repack Archive
        // ---------------------------------------------------------------------

        public int CreateArchive(
            string outputArchivePath,
            string formatTag,
            IEnumerable<string> inputPaths,
            Dictionary<string, string> optionsDict = null,
            Action<int, int, string, string> onProgress = null,
            CancellationToken ct = default)
        {
            var fmt = FormatCatalog.Instance.ArcFormats.FirstOrDefault(f =>
                string.Equals(f.Tag, formatTag, StringComparison.OrdinalIgnoreCase) && f.CanWrite);
            if (fmt == null)
                throw new ArgumentException($"Writable archive format '{formatTag}' not found.");

            var widget = fmt.GetCreationWidget();
            if (widget is IParameterFormProvider provider && optionsDict != null)
                provider.ApplyValues(optionsDict);
            var resOptions = widget != null ? fmt.GetOptions(widget) : fmt.GetDefaultOptions();

            // Gather files cleanly relative to common base directory so archive entry names are clean
            var resolvedPaths = inputPaths.Select(Path.GetFullPath).ToList();
            string baseDir;
            var entries = new List<Entry>();

            if (resolvedPaths.Count == 1 && Directory.Exists(resolvedPaths[0]))
            {
                baseDir = resolvedPaths[0];
                foreach (var file in Directory.EnumerateFiles(baseDir, "*", SearchOption.AllDirectories))
                {
                    if (Path.GetFileName(file).StartsWith(".", StringComparison.Ordinal))
                        continue;
                    string rel = Path.GetRelativePath(baseDir, file);
                    entries.Add(new Entry { Name = rel, Size = (uint)Math.Min(new FileInfo(file).Length, uint.MaxValue) });
                }
            }
            else
            {
                baseDir = Path.GetDirectoryName(resolvedPaths[0]) ?? Directory.GetCurrentDirectory();
                foreach (var p in resolvedPaths)
                {
                    if (Directory.Exists(p))
                    {
                        foreach (var file in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories))
                        {
                            if (Path.GetFileName(file).StartsWith(".", StringComparison.Ordinal))
                                continue;
                            string rel = Path.GetRelativePath(baseDir, file);
                            entries.Add(new Entry { Name = rel, Size = (uint)Math.Min(new FileInfo(file).Length, uint.MaxValue) });
                        }
                    }
                    else if (File.Exists(p))
                    {
                        string rel = Path.GetRelativePath(baseDir, p);
                        entries.Add(new Entry { Name = rel, Size = (uint)Math.Min(new FileInfo(p).Length, uint.MaxValue) });
                    }
                }
            }

            if (entries.Count == 0)
                throw new InvalidOperationException("No input files found to pack.");

            string outFull = Path.GetFullPath(outputArchivePath);
            string outDir = Path.GetDirectoryName(outFull);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            string prevCwd = Directory.GetCurrentDirectory();
            try
            {
                Directory.SetCurrentDirectory(baseDir);
                int total = entries.Count;
                using var outFs = File.Create(outFull);
                fmt.Create(outFs, entries, resOptions, (i, entry, msg) =>
                {
                    if (ct.IsCancellationRequested)
                        return ArchiveOperation.Abort;
                    onProgress?.Invoke(i, total, entry?.Name ?? "", msg ?? "Packing...");
                    return ArchiveOperation.Continue;
                });
            }
            finally
            {
                Directory.SetCurrentDirectory(prevCwd);
            }

            return entries.Count;
        }

        public void Dispose()
        {
            try
            {
                ResetToPhysical();
            }
            catch { }

            try
            {
                if (Directory.Exists(m_cacheDir))
                    Directory.Delete(m_cacheDir, recursive: true);
            }
            catch { }
        }
    }
}
