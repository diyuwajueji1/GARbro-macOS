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
using WmaAudio = GameRes.Formats.WmaAudio;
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
        public string SchemeSource { get; set; }
        public int GameFileCount { get; set; }
        public int AppliedSchemeCount { get; set; }
        public string[] SkippedSchemeTags { get; set; }
        public int SkippedOptionCount { get; set; }
        public bool SchemeLoaded { get; set; }
        public string SchemeError { get; set; }
        public string[] ImageIOReadTypes { get; set; }
        public string[] ImageIOWriteTypes { get; set; }
    }

    public sealed class EntryInfoDto
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string SelectionKey { get; set; }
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
        public string[] Location { get; set; }
        public string SessionId { get; set; }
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
        public string Implementation { get; set; }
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
        public string SessionId { get; set; }
        public bool ConversionOnly { get; set; }
        public string ConvertImageFormat { get; set; } // e.g. "PNG", "BMP", "TGA", "JPEG", "TIFF", or null/empty for raw
        public string ConvertAudioFormat { get; set; } // "WAV", "OGG", or null for raw
        public bool PreserveStructure { get; set; } = true;
        public bool Overwrite { get; set; }
    }

    public sealed class ExtractSummaryDto
    {
        public int Converted { get; set; }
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
            m_cacheDir = Path.Combine(Path.GetTempPath(), $"garbro-cache-{Environment.ProcessId}");
            Directory.CreateDirectory(m_cacheDir);

            // Ensure core plugin assembly is present; MEF DirectoryCatalog discovers Arc*.dll
            _ = typeof(GameRes.Formats.KiriKiri.Xp3Opener);

            var catalog = FormatCatalog.Instance;
            catalog.ParametersRequest += OnParametersRequest;
            LoadFormatSettings();

            bool schemeLoaded = false;
            string schemeErr = null;
            string schemeSource = null;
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
                    // The original file and GARbro-Mod both report revision 148.
                    var digest = Convert.ToHexString(SHA256.HashData(fs));
                    fs.Position = 0;
                    catalog.DeserializeScheme(fs);
                    if (catalog.CurrentSchemeVersion <= 0)
                        throw new FormatException("Invalid Formats.dat revision.");
                    schemeSource = digest switch
                    {
                        "2F02DE85781FC0F6457BFD120E3D203BCB91A0C457A6240B80CD6453D6904ABF" => "GARbro-Mod",
                        "54039FDE222592C911536B0BD3F4D931BD580C66AFD96EAEFECE34EA872F2982" => "GARbro",
                        _ => "Formats.dat"
                    };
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
                SchemeSource = schemeSource,
                GameFileCount = catalog.GameFileCount,
                AppliedSchemeCount = catalog.AppliedSchemeCount,
                SkippedSchemeTags = catalog.SkippedSchemeTags,
                SkippedOptionCount = catalog.SkippedOptionCount,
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

        // Older clients used BIN/DXLIB. Resolve it on input only, so the
        // format registry and Formats.dat continue to use a single DXA8 tag.
        internal static string CanonicalFormatTag(string tag) =>
            string.Equals(tag, "BIN/DXLIB", StringComparison.OrdinalIgnoreCase) ? "DXA8" : tag;

        public List<FormatInfoDto> ListFormats(string typeFilter = null, bool writableOnly = false, string search = null)
        {
            IEnumerable<IResource> list = FormatCatalog.Instance.Formats;
            if (!string.IsNullOrWhiteSpace(typeFilter))
                list = list.Where(f => string.Equals(f.Type, typeFilter, StringComparison.OrdinalIgnoreCase));
            if (writableOnly)
                list = list.Where(f => f.CanWrite);
            if (!string.IsNullOrWhiteSpace(search))
            {
                string q = CanonicalFormatTag(search.Trim());
                list = list.Where(f =>
                    (f.Tag?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (f.Description?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (f.Extensions?.Any(ext => ext.Contains(q, StringComparison.OrdinalIgnoreCase)) ?? false));
            }
            return list.Select(f => new FormatInfoDto
            {
                Implementation = f.GetType().FullName,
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
                        ValueType = val is Encoding ? "Encoding" : val?.GetType().Name ?? "String",
                        Value = SettingText(val),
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

        // Saving the entire upstream settings object would also persist transient
        // archive passwords. Only store explicit format preferences.
        private static string SettingsPath => Path.Combine(
            Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "GARbro", "FormatSettings.json");

        private static string SettingText(object value) =>
            value is Encoding encoding ? encoding.CodePage.ToString() : value?.ToString() ?? "";

        private static Dictionary<string, string> ReadFormatSettings()
        {
            if (!File.Exists(SettingsPath)) return new();
            return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SettingsPath)) ?? new();
        }

        private static void LoadFormatSettings()
        {
            Dictionary<string, string> saved;
            try { saved = ReadFormatSettings(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                // A broken preferences file must not prevent the engine from starting.
                return;
            }
            if (saved.Count == 0) return;
            foreach (var format in FormatCatalog.Instance.Formats)
            {
                if (format.Settings == null) continue;
                foreach (var setting in format.Settings)
                {
                    if (!saved.TryGetValue(setting.Name, out var raw)) continue;
                    try { setting.Value = ParseSetting(setting, raw); }
                    catch (ArgumentException) { } // Ignore obsolete values individually.
                }
            }
        }

        private static object ParseSetting(IResourceSetting setting, string raw)
        {
            object value;
            switch (setting.Value)
            {
                case bool when bool.TryParse(raw, out var flag): value = flag; break;
                case int when int.TryParse(raw, out var number): value = number; break;
                case uint when uint.TryParse(raw, out var unsigned): value = unsigned; break;
                case string when setting is FixedSetSetting { ValuesSet: not null }: value = raw; break;
                case Encoding when int.TryParse(raw, out var page) && page > 0:
                    try { value = Encoding.GetEncoding(page); }
                    catch (NotSupportedException ex) { throw new ArgumentException("Unsupported code page.", ex); }
                    break;
                default: throw new ArgumentException($"Invalid value for {setting.Name}.");
            }
            if (setting is FixedGaugeSetting gauge && value is int n && (n < gauge.Min || n > gauge.Max))
                throw new ArgumentException($"{setting.Name} must be between {gauge.Min} and {gauge.Max}.");
            if (setting is FixedSetSetting choices && choices.ValuesSet != null && !choices.ValuesSet.Cast<object>().Contains(value))
                throw new ArgumentException($"Unsupported choice for {setting.Name}.");
            return value;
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
                    var value = ParseSetting(s, rawValue);
                    var saved = ReadFormatSettings();
                    saved[s.Name] = SettingText(value);
                    var previous = s.Value;
                    s.Value = value;
                    try
                    {
                        WriteAtomically(SettingsPath, true, default, stream => System.Text.Json.JsonSerializer.Serialize(stream, saved));
                    }
                    catch
                    {
                        s.Value = previous;
                        throw;
                    }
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

        // Immutable location components are separate from the human-readable path.
        private string m_sessionId = Guid.NewGuid().ToString("N");
        // Swift String equality also folds canonically equivalent Unicode names.
        // Give colliding rows opaque, session-bound keys. They are never filesystem paths.
        private readonly Dictionary<string, Entry> m_rowKeys = new(StringComparer.Ordinal);

        private void InvalidateListing()
        {
            m_sessionId = Guid.NewGuid().ToString("N");
            m_rowKeys.Clear();
        }

        private Entry FindEntry(string key)
        {
            if (!key.StartsWith('\0')) return VFS.FindFile(key);
            if (m_rowKeys.TryGetValue(key, out var entry)) return entry;
            throw new InvalidOperationException("The file selection is no longer available.");
        }

        public DirectoryListingDto Refresh()
        {
            var location = VFS.FullPath.ToList();
            InvalidateListing();
            ResetToPhysical();
            return RestoreLocation(location);
        }

        public DirectoryListingDto RestoreLocation(List<string> location)
        {
            if (location == null || location.Count == 0 || !Path.IsPathFullyQualified(location[0]))
                throw new ArgumentException("Invalid location.");
            if (location.Count == 1)
                return NavigateToPath(location[0]);

            var parts = location.ToArray();
            InvalidateListing();
            var current = VFS.FullPath.ToArray();
            if (current.Length == 1 || current[0] != parts[0])
            {
                ResetToPhysical();
                VFS.Top.CurrentDirectory = Path.GetDirectoryName(parts[0]);
            }
            VFS.FullPath = parts;
            return GetCurrentListing();
        }

        public DirectoryListingDto NavigateToPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            path = Path.GetFullPath(path);

            InvalidateListing();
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

            var entry = FindEntry(entryName);
            if (!VFS.IsVirtual && Directory.Exists(entryName))
                VFS.Top.CurrentDirectory = entryName;
            else
            {
                if (entryName.StartsWith('\0')) VFS.Flush();
                VFS.ChDir(entry);
            }
            // A failed format probe leaves the current listing and its row keys valid.
            InvalidateListing();
            return GetCurrentListing();
        }

        public DirectoryListingDto GoUp()
        {
            InvalidateListing();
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
            var current = VFS.FullPath.ToArray();
            if (depth <= 0)
            {
                InvalidateListing();
                ResetToPhysical();
                return GetCurrentListing();
            }
            if (depth >= current.Length) return GetCurrentListing();
            return RestoreLocation(current.Take(depth).Append("").ToList());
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
                Location = fullPath,
                SessionId = m_sessionId,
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
                var subdirs = fullPath[^1].Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < subdirs.Length; ++i)
                {
                    listing.Breadcrumbs.Add(new BreadcrumbDto
                    {
                        Label = subdirs[i],
                        Path = string.Join("/", subdirs.Take(i + 1)),
                        IsVirtual = true,
                        Depth = fullPath.Length + i,
                    });
                }
            }

            var rows = new Dictionary<string, (Entry File, EntryInfoDto Info, int Count)>(StringComparer.Ordinal);
            void Distinguish(Entry file, EntryInfoDto info, int ordinal)
            {
                info.SelectionKey = $"\0{m_sessionId}:{m_rowKeys.Count}";
                info.DisplayName += $" [{ordinal}]";
                m_rowKeys.Add(info.SelectionKey, file);
            }
            m_rowKeys.Clear();
            foreach (var entry in VFS.GetFiles())
            {
                bool isDir = entry is SubDirEntry;
                string normName = entry.Name;
                string displayName = GetDisplayName(normName, VFS.Top.CurrentDirectory);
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
                if (listing.IsVirtual)
                {
                    string key = entry.Name.Normalize();
                    if (rows.TryGetValue(key, out var first))
                    {
                        if (first.Count == 1) Distinguish(first.File, first.Info, 1);
                        Distinguish(entry, dto, ++first.Count);
                        rows[key] = first;
                    }
                    else rows.Add(key, (entry, dto, 1));
                }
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

        internal static string GuessType(string name)
        {
            string ext = Path.GetExtension(name.Replace('\\', '/')).TrimStart('.').ToLowerInvariant();
            if (ext is "txt" or "ks" or "tjs" or "scn" or "ini" or "json" or "xml" or "lua" or "py" or "csv" or "asd" or "cfg" or "log" or "md" or "yaml" or "yml")
                return "script";
            if (ext is "png" or "jpg" or "jpeg" or "bmp" or "tga" or "tif" or "tiff" or "gif" or "webp" or "psd")
                return "image";
            if (ext is "wma" or "wav" or "ogg" or "mp3" or "aiff" or "aif" or "flac" or "opus" or "m4a")
                return "audio";
            return "";
        }

        // ---------------------------------------------------------------------
        // Preview (Writes decoded image/audio to temp cache file; NO Base64!)
        // ---------------------------------------------------------------------

        public PreviewResultDto PreviewEntry(string entryName, string textEncoding = "shift-jis", CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Entry entry = FindEntry(entryName);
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
                            string pngPath = AllocateCacheFile(entryName, ".png");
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
                    using var sound = ReadAudio(bin, ct);
                    if (sound != null)
                    {
                        ct.ThrowIfCancellationRequested();
                        string wavPath = AllocateCacheFile(entryName, ".wav");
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
                catch (NotSupportedException) when (ext == "wma") { throw; }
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
            long totalLen = entry is PackedEntry packed && packed.UnpackedSize > 0
                ? packed.UnpackedSize : entry.Size;
            bool truncated;
            using (var stream = VFS.OpenStream(entry))
            {
                // Compressed byte counts say nothing about a non-seekable stream's length.
                sample = new byte[MaxTextBytes + 1];
                int got = 0;
                while (got < sample.Length)
                {
                    ct.ThrowIfCancellationRequested();
                    int n = stream.Read(sample, got, sample.Length - got);
                    if (n == 0) break;
                    got += n;
                }
                truncated = got > MaxTextBytes;
                totalLen = truncated ? Math.Max(totalLen, got) : got;
                Array.Resize(ref sample, Math.Min(got, MaxTextBytes));
            }

            Encoding enc = ResolveEncoding(textEncoding, sample, truncated, out string resolvedEncName);
            bool looksText = effectiveType == "script" || IsLikelyText(sample, enc);
            // Keep a final partial multi-byte character in the decoder when preview is capped.
            var chars = new char[enc.GetMaxCharCount(sample.Length)];
            int decoded = enc.GetDecoder().GetChars(sample, 0, sample.Length, chars, 0, !truncated);
            string textContent = new string(chars, 0, decoded);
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

        private static Encoding ResolveEncoding(string requested, byte[] sample, bool truncated, out string resolvedName)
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
                    utf8Strict.GetDecoder().GetCharCount(sample, 0, sample.Length, !truncated);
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
        // Extract from the currently listed archive
        // ---------------------------------------------------------------------

        public ExtractSummaryDto ExtractFromCurrentVfs(
            ExtractOptionsDto opts,
            Action<int, int, string, string> onProgress = null,
            CancellationToken ct = default)
        {
            if (!VFS.IsVirtual || opts.SessionId != m_sessionId)
                throw new InvalidOperationException("The archive changed. Refresh the listing and select the entries again.");
            if (string.IsNullOrWhiteSpace(opts.OutputDirectory))
                throw new ArgumentException("Output directory is required.");

            string outDir = Path.GetFullPath(opts.OutputDirectory);
            string imageTag = opts.ConvertImageFormat?.ToUpperInvariant();
            string audioTag = opts.ConvertAudioFormat?.ToUpperInvariant();
            if (imageTag == "ORIGINAL") imageTag = null;
            if (audioTag == "ORIGINAL") audioTag = null;
            var imageFormat = imageTag == null ? null : ImageFormat.FindByTag(imageTag);
            if (imageTag != null && imageFormat?.CanWrite != true)
                throw new ArgumentException($"Unsupported image output: {imageTag}");
            if (audioTag != null && audioTag != "WAV" && audioTag != "OGG")
                throw new ArgumentException($"Unsupported audio output: {audioTag}");
            if (opts.ConversionOnly && (imageTag == null) == (audioTag == null))
                throw new ArgumentException("Choose exactly one conversion target.");

            var targets = ResolveExtractionTargets(opts.EntryNames);
            var summary = new ExtractSummaryDto { OutputDirectory = outDir };
            if (targets.Count == 0) return summary;
            Directory.CreateDirectory(outDir);
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var nextSuffix = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string prevCwd = Directory.GetCurrentDirectory();
            try
            {
                Directory.SetCurrentDirectory(outDir);
                for (int i = 0; i < targets.Count; i++)
                {
                    var entry = targets[i];
                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        onProgress?.Invoke(i + 1, targets.Count, entry.Name, $"Extracting {entry.Name}");
                        string relative = opts.PreserveStructure ? entry.Name : Path.GetFileName(entry.Name.Replace('\\', '/'));
                        string type = string.IsNullOrEmpty(entry.Type) ? GuessType(entry.Name) : entry.Type;
                        bool image = imageFormat != null && (opts.ConversionOnly || type == "image");
                        bool audio = audioTag != null && (opts.ConversionOnly || type == "audio");
                        if (image)
                            relative = Path.ChangeExtension(relative, imageFormat.Extensions.FirstOrDefault() ?? imageTag.ToLowerInvariant());
                        else if (audio)
                            relative = Path.ChangeExtension(relative, audioTag.ToLowerInvariant());

                        string original = PhysicalFileSystem.CreatePath(relative);
                        string output = original;
                        // Never replace a file produced earlier in the same batch, even in overwrite mode.
                        int suffix = nextSuffix.GetValueOrDefault(original, 2);
                        while (!reserved.Add(output.Normalize()))
                        {
                            string leaf = $"{Path.GetFileNameWithoutExtension(original)} ({suffix++}){Path.GetExtension(original)}";
                            output = Path.Combine(Path.GetDirectoryName(original), leaf);
                        }
                        if (suffix > 2) nextSuffix[original] = suffix;
                        if (SamePath(output, VFS.FullPath.First()))
                            throw new IOException("The output would replace the open archive.");
                        if (!opts.Overwrite && File.Exists(output))
                        {
                            summary.Skipped++;
                            continue;
                        }

                        WriteAtomically(output, opts.Overwrite, ct, dest =>
                        {
                            if (image)
                            {
                                using var dec = VFS.OpenImage(entry);
                                var data = dec?.Image ?? throw new InvalidDataException("Unable to decode image.");
                                imageFormat.Write(dest, data);
                            }
                            else if (audio)
                            {
                                using var input = VFS.OpenBinaryStream(entry);
                                WriteAudio(input, dest, audioTag, ct);
                            }
                            else
                            {
                                using var src = VFS.OpenStream(entry);
                                src.CopyToAsync(dest, 81920, ct).GetAwaiter().GetResult();
                            }
                        });
                        if (image || audio) summary.Converted++;
                        summary.Extracted++;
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
            finally { Directory.SetCurrentDirectory(prevCwd); }
            return summary;
        }

        private static bool SamePath(string a, string b) =>
            string.Equals(Path.GetFullPath(a).Normalize(), Path.GetFullPath(b).Normalize(), StringComparison.OrdinalIgnoreCase);

        private static void WriteAtomically(string path, bool overwrite, CancellationToken ct, Action<Stream> writer)
        {
            ct.ThrowIfCancellationRequested();
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(dir);
            if (new FileInfo(path).LinkTarget != null)
                throw new IOException("Refusing to replace a symbolic link.");
            if (!overwrite && File.Exists(path))
                throw new IOException("Output already exists.");
            string temp = Path.Combine(dir, ".garbro-" + Guid.NewGuid().ToString("N") + ".tmp");
            var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            try
            {
                using (stream) writer(stream);
                ct.ThrowIfCancellationRequested();
                File.Move(temp, path, overwrite);
            }
            catch
            {
                File.Delete(temp);
                throw;
            }
        }

        private static SoundInput ReadAudio(IBinaryStream input, CancellationToken ct) =>
            input.Signature == WmaAudio.AsfSignature ? WmaAudio.Decode(input, ct) : AudioFormat.Read(input);

        private static void WriteAudio(IBinaryStream input, Stream dest, string tag, CancellationToken ct)
        {
            using var sound = ReadAudio(input, ct) ?? throw new InvalidDataException("Unable to decode audio.");
            if (tag == "OGG") VorbisWriter.Encode(sound, dest, ct);
            else AudioFormat.Wav.Write(sound, dest);
        }

        private List<Entry> ResolveExtractionTargets(List<string> entryNames)
        {
            if (entryNames == null)
            {
                return VFS.Top.GetFilesRecursive().Where(e => e is not SubDirEntry).ToList();
            }

            var resolved = new List<Entry>();
            var treeFs = VFS.Top as TreeArchiveFileSystem;

            foreach (var name in entryNames.Distinct(StringComparer.Ordinal))
            {
                if (name == "..") continue;
                var entry = FindEntry(name);
                if (entry is SubDirEntry sub)
                {
                    if (treeFs != null)
                        resolved.AddRange(treeFs.GetFilesRecursive(new[] { sub }));
                }
                else if (!name.StartsWith('\0') && VFS.Top is ArchiveFileSystem archive)
                {
                    // CLI names and globs address every occurrence of that exact path.
                    archive.AddEntriesWithSameName(resolved, entry);
                }
                else resolved.Add(entry);
            }
            return resolved.Distinct().ToList();
        }

        // ---------------------------------------------------------------------
        // Convert single file (image or audio)
        // ---------------------------------------------------------------------

        public string ConvertFile(string inputPath, string outputPath, string targetFormatTag,
                                  CancellationToken ct = default, bool overwrite = false)
        {
            inputPath = Path.GetFullPath(inputPath);
            outputPath = Path.GetFullPath(outputPath);
            if (SamePath(inputPath, outputPath)) throw new IOException("Input and output must be different files.");
            string tag = targetFormatTag.Trim().ToUpperInvariant();
            if (tag == "JPG") tag = "JPEG";
            if (tag == "TIF") tag = "TIFF";
            using var fs = File.OpenRead(inputPath);
            using var bin = new BinaryStream(fs, inputPath);
            WriteAtomically(outputPath, overwrite, ct, dest =>
            {
                if (tag == "WAV" || tag == "OGG")
                {
                    WriteAudio(bin, dest, tag, ct);
                    return;
                }
                var fmt = ImageFormat.FindByTag(tag);
                if (fmt?.CanWrite != true) throw new NotSupportedException($"Unsupported conversion format: {tag}");
                var image = ImageFormat.Read(bin) ?? throw new InvalidFormatException($"Unrecognized image: {inputPath}");
                fmt.Write(dest, image);
            });
            return outputPath;
        }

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
            // Omitting RPC options must apply the same creation defaults as an
            // empty CLI option set, even after opening an archive in this session.
            if (widget is IParameterFormProvider provider)
                provider.ApplyValues(optionsDict ?? new Dictionary<string, string>());
            var resOptions = widget != null ? fmt.GetOptions(widget) : fmt.GetDefaultOptions();

            // GARbro's format writers read Entry.Name relative to the working directory.
            // Use a common base and keep absolute source names separate until validation finishes.
            var sources = inputPaths.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
                .Distinct(StringComparer.Ordinal).ToList();
            if (sources.Count == 0) throw new ArgumentException("No inputs.");
            string outFull = Path.GetFullPath(outputArchivePath);
            var inputs = new HashSet<string>(StringComparer.Ordinal);
            var files = new List<string>();
            foreach (var p in sources)
            {
                ct.ThrowIfCancellationRequested();
                if (File.Exists(p))
                {
                    if (SamePath(p, outFull))
                        throw new IOException("The output archive is also an input file.");
                    if (inputs.Add(p)) files.Add(p);
                }
                else if (Directory.Exists(p))
                {
                    var scan = new EnumerationOptions {
                        RecurseSubdirectories = true, IgnoreInaccessible = false,
                        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden
                    };
                    foreach (var file in Directory.EnumerateFiles(p, "*", scan))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!Path.GetFileName(file).StartsWith(".", StringComparison.Ordinal) && !SamePath(file, outFull) && inputs.Add(file)) files.Add(file);
                    }
                }
                else throw new FileNotFoundException($"Missing input: {p}", p);
            }
            if (files.Count == 0) throw new InvalidOperationException("No input files found to pack.");
            string baseDir = sources.Count == 1 && Directory.Exists(sources[0]) ? sources[0] :
                Path.GetDirectoryName(sources[0]) ?? Path.GetPathRoot(sources[0]);
            foreach (var source in sources.Skip(1))
            {
                while (!source.StartsWith(Path.EndsInDirectorySeparator(baseDir) ? baseDir : baseDir + "/", StringComparison.Ordinal))
                    baseDir = Path.GetDirectoryName(baseDir) ?? throw new ArgumentException("No common source folder.");
            }

            var entries = new List<Entry>();
            foreach (string file in files)
            {
                string rel = Path.GetRelativePath(baseDir, file);
                if (Path.IsPathRooted(rel) || rel == ".." || rel.StartsWith("../", StringComparison.Ordinal) || rel.Contains('\\'))
                    throw new InvalidDataException($"Invalid archive path: {rel}");
                long size = new FileInfo(file).Length;
                if (size > uint.MaxValue) throw new IOException($"File too large for this archive writer: {rel}");
                entries.Add(new Entry { Name = rel, Size = (uint)size });
            }

            string prevCwd = Directory.GetCurrentDirectory();
            try
            {
                Directory.SetCurrentDirectory(baseDir);
                WriteAtomically(outFull, true, ct, destination =>
                    fmt.Create(destination, entries, resOptions, (i, entry, msg) =>
                    {
                        // Some original writers ignore the return value of EntryCallback.
                        ct.ThrowIfCancellationRequested();
                        onProgress?.Invoke(i, entries.Count, entry?.Name ?? "", msg ?? "Packing...");
                        return ArchiveOperation.Continue;
                    }));
            }
            finally { Directory.SetCurrentDirectory(prevCwd); }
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
