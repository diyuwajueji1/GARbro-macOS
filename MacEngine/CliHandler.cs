// GARbro-macOS - Command-line interface (garbro-cli) sharing the full GARbro .NET 10 core
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameRes;

namespace GARbro.MacEngine
{
    public static class CliHandler
    {
        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        };

        public static int Run(string[] args)
        {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            {
                PrintUsage();
                return 0;
            }

            using var engine = new EngineCore();
            string cmd = args[0].ToLowerInvariant();
            var rest = args.Skip(1).ToArray();

            try
            {
                foreach (string flag in ValueFlags)
                    if (rest.LastOrDefault() == flag) throw new ArgumentException($"Missing value for {flag}");
                return cmd switch
                {
                    "status" => RunStatus(engine, rest),
                    "formats" => RunFormats(engine, rest),
                    "list" or "ls" => RunList(engine, rest),
                    "extract" or "x" => RunExtract(engine, rest),
                    "convert" => RunConvert(engine, rest),
                    "create" or "pack" => RunCreate(engine, rest),
                    "info" => RunInfo(engine, rest),
                    "params" => RunParams(engine, rest),
                    "settings" => RunSettings(engine, rest),
                    _ => UnknownCommand(cmd),
                };
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return 1;
            }
        }

        private static int UnknownCommand(string cmd)
        {
            Console.Error.WriteLine($"Unknown command: {cmd}");
            PrintUsage();
            return 2;
        }

        private static int RunStatus(EngineCore engine, string[] args)
        {
            bool asJson = args.Contains("--json");
            if (asJson)
            {
                Console.WriteLine(JsonSerializer.Serialize(engine.Status, JsonOpts));
                return 0;
            }
            var s = engine.Status;
            Console.WriteLine("GARbro for macOS (Apple Silicon / .NET 10)");
            Console.WriteLine($"  Archive formats : {s.ArchiveFormats} ({s.WritableArchiveFormats} writable)");
            Console.WriteLine($"  Image formats   : {s.ImageFormats} ({s.WritableImageFormats} writable)");
            Console.WriteLine($"  Audio formats   : {s.AudioFormats}");
            Console.WriteLine($"  Script formats  : {s.ScriptFormats}");
            Console.WriteLine($"  Scheme DB       : {(s.SchemeLoaded ? $"loaded (v{s.SchemeVersion})" : $"not loaded ({s.SchemeError})")}");
            Console.WriteLine($"  ImageIO read    : {s.ImageIOReadTypes.Length} UTIs");
            Console.WriteLine($"  ImageIO write   : {s.ImageIOWriteTypes.Length} UTIs");
            return 0;
        }

        private static int RunFormats(EngineCore engine, string[] args)
        {
            string typeFilter = GetOptionValue(args, "--type");
            string search = GetOptionValue(args, "--search");
            bool writableOnly = args.Contains("--writable");
            bool asJson = args.Contains("--json");

            var list = engine.ListFormats(typeFilter, writableOnly, search);
            if (asJson)
            {
                Console.WriteLine(JsonSerializer.Serialize(list, JsonOpts));
                return 0;
            }
            foreach (var f in list)
            {
                string rw = f.CanWrite ? "RW" : "R ";
                string exts = string.Join(",", f.Extensions);
                Console.WriteLine($"{f.Type,-8} {rw}  {f.Tag,-18} {f.Description} [{exts}]");
            }
            Console.WriteLine($"\nTotal: {list.Count} format(s)");
            return 0;
        }

        private static int RunList(EngineCore engine, string[] args)
        {
            ApplyCliParameters(engine, args);
            bool asJson = args.Contains("--json");
            string archive = GetPositional(args, 0);
            if (string.IsNullOrEmpty(archive))
            {
                Console.Error.WriteLine("Usage: garbro-cli list <archive> [--scheme NAME] [--password PW] [--option k=v] [--json]");
                return 2;
            }

            archive = Path.GetFullPath(archive);
            if (!File.Exists(archive)) throw new FileNotFoundException("Archive file not found.", archive);
            engine.NavigateToPath(archive);
            var entries = VFS.Top.GetFilesRecursive()
                .Where(e => e is not SubDirEntry)
                .OrderBy(e => e.Offset)
                .Select(e => new EntryInfoDto
                {
                    Name = e.Name,
                    DisplayName = Path.GetFileName(e.Name.Replace('\\', '/')),
                    Type = e.Type,
                    Offset = e.Offset,
                    Size = e.Size,
                    UnpackedSize = e is PackedEntry pe ? pe.UnpackedSize : e.Size,
                    IsPacked = e is PackedEntry pe2 && pe2.IsPacked,
                    Extension = Path.GetExtension(e.Name.Replace('\\', '/')).TrimStart('.').ToLowerInvariant(),
                }).ToList();

            if (asJson)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    archive = Path.GetFullPath(archive),
                    format = VFS.CurrentArchive?.Tag,
                    description = VFS.CurrentArchive?.Description,
                    count = entries.Count,
                    entries
                }, JsonOpts));
                return 0;
            }

            Console.WriteLine($"Archive: {archive} [{VFS.CurrentArchive?.Tag}] ({entries.Count} entries)");
            foreach (var e in entries)
            {
                Console.WriteLine($"{e.Size,10}  0x{e.Offset:X8}  {e.Type,-8}  {e.Name}");
            }
            return 0;
        }

        private static int RunExtract(EngineCore engine, string[] args)
        {
            ApplyCliParameters(engine, args);
            string archive = GetPositional(args, 0);
            string outDir = GetOptionValue(args, "-o") ?? GetOptionValue(args, "--output");
            string convertImg = GetOptionValue(args, "--convert-image");
            string convertAud = GetOptionValue(args, "--convert-audio");
            string filter = GetOptionValue(args, "--filter");
            bool flat = args.Contains("--flat");
            bool overwrite = args.Contains("--overwrite") && !args.Contains("--no-overwrite");
            bool asJson = args.Contains("--json");
            var specificEntries = GetMultiOptionValues(args, "--entry");

            if (string.IsNullOrEmpty(archive))
            {
                Console.Error.WriteLine("Usage: garbro-cli extract <archive> -o <outdir> [--entry NAME]... [--filter GLOB] [--convert-image PNG|BMP|TGA|JPEG|TIFF] [--convert-audio WAV|OGG]");
                return 2;
            }
            if (string.IsNullOrEmpty(outDir))
            {
                outDir = Path.Combine(
                    Path.GetDirectoryName(Path.GetFullPath(archive)) ?? Directory.GetCurrentDirectory(),
                    Path.GetFileNameWithoutExtension(archive) + "_extracted");
            }

            outDir = Path.GetFullPath(outDir);
            if (args.Contains("--convert-audio") && string.IsNullOrWhiteSpace(convertAud))
                throw new ArgumentException("--convert-audio requires an audio format.");
            if (args.Contains("--convert-image") && string.IsNullOrWhiteSpace(convertImg))
                throw new ArgumentException("--convert-image requires an image format.");
            if (args.Contains("--filter") && string.IsNullOrWhiteSpace(filter))
                throw new ArgumentException("--filter requires a non-empty pattern.");
            if (args.Contains("--entry") && specificEntries.Count == 0)
                throw new ArgumentException("--entry requires a name.");
            if (specificEntries.Count > 0 && filter != null)
                throw new ArgumentException("Specify either --entry or --filter.");
            var listing = engine.NavigateToPath(archive);
            if (!listing.IsVirtual) throw new ArgumentException("Expected an archive file.");

            if (!string.IsNullOrWhiteSpace(filter))
            {
                var glob = new FileNameGlob(filter);
                specificEntries = VFS.Top.GetFilesRecursive()
                    .Where(e => e is not SubDirEntry && (glob.IsMatch(e.Name) || glob.IsMatch(Path.GetFileName(e.Name.Replace('\\', '/')))))
                    .Select(e => e.Name)
                    .ToList();
            }

            var opts = new ExtractOptionsDto
            {
                OutputDirectory = outDir,
                SessionId = listing.SessionId,
                EntryNames = filter != null || specificEntries.Count > 0 ? specificEntries : null,
                ConvertImageFormat = convertImg,
                ConvertAudioFormat = convertAud,
                PreserveStructure = !flat,
                Overwrite = overwrite,
            };

            var summary = engine.ExtractFromCurrentVfs(opts, (cur, total, name, msg) =>
            {
                if (!asJson)
                    Console.WriteLine($"[{cur}/{total}] {name}");
            });

            if (asJson)
                Console.WriteLine(JsonSerializer.Serialize(summary, JsonOpts));
            else
            {
                Console.WriteLine($"Done: extracted={summary.Extracted}, converted={summary.Converted}, skipped={summary.Skipped}, failed={summary.Failed} -> {summary.OutputDirectory}");
                foreach (var error in summary.Errors) Console.Error.WriteLine(error);
            }

            return summary.Failed > 0 ? 1 : 0;
        }

        private static int RunConvert(EngineCore engine, string[] args)
        {
            ApplyCliParameters(engine, args);
            string input = GetPositional(args, 0);
            string output = GetOptionValue(args, "-o") ?? GetOptionValue(args, "--output");
            string format = GetOptionValue(args, "--format") ?? GetOptionValue(args, "-f");

            if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(output))
            {
                Console.Error.WriteLine("Usage: garbro-cli convert <input> -o <output> [--format PNG|BMP|TGA|JPEG|TIFF|WAV|OGG] [--overwrite]");
                return 2;
            }
            if (string.IsNullOrEmpty(format))
                format = Path.GetExtension(output).TrimStart('.').ToUpperInvariant();

            string outPath = engine.ConvertFile(input, output, format, overwrite: args.Contains("--overwrite"));
            Console.WriteLine($"Converted -> {outPath}");
            return 0;
        }

        private static int RunCreate(EngineCore engine, string[] args)
        {
            string outArc = GetPositional(args, 0);
            string format = GetOptionValue(args, "--format") ?? GetOptionValue(args, "-f");
            var inputs = GetPositionals(args).Skip(1).ToList();
            var opts = ParseKeyValueOptions(args);

            if (string.IsNullOrEmpty(outArc) || string.IsNullOrEmpty(format) || inputs.Count == 0)
            {
                Console.Error.WriteLine("Usage: garbro-cli create <output-archive> --format <TAG> <files-or-dir...> [--option key=value]");
                return 2;
            }

            int count = engine.CreateArchive(outArc, format, inputs, opts, (i, total, name, msg) =>
            {
                if (!string.IsNullOrEmpty(name))
                    Console.WriteLine($"[{i}/{total}] {name}");
            });
            Console.WriteLine($"Created {outArc} ({format}) with {count} file(s).");
            return 0;
        }

        private static int RunInfo(EngineCore engine, string[] args)
        {
            ApplyCliParameters(engine, args);
            string target = GetPositional(args, 0);
            bool asJson = args.Contains("--json");
            if (string.IsNullOrEmpty(target))
            {
                Console.Error.WriteLine("Usage: garbro-cli info <file> [--json]");
                return 2;
            }

            string full = Path.GetFullPath(target);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
                VFS.Top.CurrentDirectory = dir;

            var preview = engine.PreviewEntry(full);
            if (asJson)
            {
                Console.WriteLine(JsonSerializer.Serialize(preview, JsonOpts));
            }
            else
            {
                Console.WriteLine($"File   : {full}");
                Console.WriteLine($"Kind   : {preview.Kind} ({preview.FormatTag} - {preview.FormatDescription})");
                Console.WriteLine($"Size   : {preview.Size} bytes");
                if (preview.Width.HasValue)
                    Console.WriteLine($"Image  : {preview.Width}x{preview.Height}, {preview.Bpp} bpp ({preview.PixelFormat}), offset=({preview.OffsetX},{preview.OffsetY})");
                if (preview.SampleRate.HasValue)
                    Console.WriteLine($"Audio  : {preview.SampleRate} Hz, {preview.Channels} ch, {preview.BitsPerSample}-bit, {preview.DurationSeconds:F2}s");
            }
            return 0;
        }

        private static int RunParams(EngineCore engine, string[] args)
        {
            string tag = GetPositional(args, 0);
            bool creation = args.Contains("--creation");
            if (string.IsNullOrEmpty(tag))
            {
                Console.Error.WriteLine("Usage: garbro-cli params <format-tag> [--creation]");
                return 2;
            }
            var fmt = FormatCatalog.Instance.Formats.FirstOrDefault(f => string.Equals(f.Tag, tag, StringComparison.OrdinalIgnoreCase));
            if (fmt == null)
            {
                Console.Error.WriteLine($"Format not found: {tag}");
                return 1;
            }
            object widget = creation ? fmt.GetCreationWidget() : fmt.GetAccessWidget();
            if (widget is GameRes.MacCompat.Parameters.IParameterFormProvider p)
                Console.WriteLine(JsonSerializer.Serialize(p.DescribeForm(fmt.Tag, null, creation), JsonOpts));
            else
                Console.WriteLine("{}");
            return 0;
        }

        private static int RunSettings(EngineCore engine, string[] args)
        {
            if (args.Length >= 3 && args[0] == "set")
            {
                bool ok = engine.SetSetting(args[1], args[2]);
                Console.WriteLine(ok ? $"Updated {args[1]} = {args[2]}" : $"Setting not found: {args[1]}");
                return ok ? 0 : 1;
            }
            var settings = engine.GetSettings();
            if (args.Contains("--json"))
                Console.WriteLine(JsonSerializer.Serialize(settings, JsonOpts));
            else
                foreach (var s in settings)
                    Console.WriteLine($"{s.FormatTag,-14} {s.Name,-28} = {s.Value} ({s.Text})");
            return 0;
        }

        private static void ApplyCliParameters(EngineCore engine, string[] args)
        {
            var dict = ParseKeyValueOptions(args);
            string scheme = GetOptionValue(args, "--scheme");
            string password = GetOptionValue(args, "--password");
            if (!string.IsNullOrEmpty(scheme))
            {
                dict["scheme"] = scheme;
                dict["title"] = scheme;
            }
            if (!string.IsNullOrEmpty(password))
            {
                dict["password"] = password;
                dict["passphrase"] = password;
                dict["key"] = password;
            }
            if (dict.Count > 0)
                engine.PresetParameters = dict;
        }

        private static Dictionary<string, string> ParseKeyValueOptions(string[] args)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in GetMultiOptionValues(args, "--option"))
            {
                int eq = raw.IndexOf('=');
                if (eq > 0)
                    dict[raw.Substring(0, eq).Trim()] = raw.Substring(eq + 1);
            }
            return dict;
        }

        private static readonly HashSet<string> ValueFlags = new HashSet<string>(StringComparer.Ordinal)
        {
            "-o", "--output", "-f", "--format", "--type", "--search", "--scheme", "--password",
            "--option", "--entry", "--filter", "--convert-image", "--convert-audio"
        };

        private static string GetOptionValue(string[] args, string flag)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == flag) return args[i + 1];
            return null;
        }

        private static List<string> GetMultiOptionValues(string[] args, string flag)
        {
            var list = new List<string>();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == flag) list.Add(args[i + 1]);
            return list;
        }

        private static List<string> GetPositionals(string[] args)
        {
            var list = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (ValueFlags.Contains(args[i])) { i++; continue; }
                if (args[i].StartsWith("-", StringComparison.Ordinal)) continue;
                list.Add(args[i]);
            }
            return list;
        }

        private static string GetPositional(string[] args, int index)
        {
            var list = GetPositionals(args);
            return index < list.Count ? list[index] : null;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("garbro-cli — GARbro for macOS (GPL-2.0-only)");
            Console.WriteLine("Usage:");
            Console.WriteLine("  garbro-cli status [--json]");
            Console.WriteLine("  garbro-cli formats [--type archive|image|audio|script] [--writable] [--search Q] [--json]");
            Console.WriteLine("  garbro-cli list <archive> [--scheme NAME] [--password PW] [--option k=v] [--json]");
            Console.WriteLine("  garbro-cli extract <archive> -o <outdir> [--entry NAME]... [--filter GLOB]");
            Console.WriteLine("             [--convert-image PNG|BMP|TGA|JPEG|TIFF] [--convert-audio WAV|OGG] [--flat] [--overwrite]");
            Console.WriteLine("  garbro-cli convert <input> -o <output> [--format PNG|BMP|TGA|JPEG|TIFF|WAV|OGG] [--overwrite]");
            Console.WriteLine("  garbro-cli create <output-archive> --format <TAG> <files-or-dir...> [--option k=v]");
            Console.WriteLine("  garbro-cli info <file> [--json]");
            Console.WriteLine("  garbro-cli params <format-tag> [--creation]");
            Console.WriteLine("  garbro-cli settings [set <name> <value>] [--json]");
            Console.WriteLine("  garbro-cli --server                  Start JSON-RPC daemon for GARbro.app");
        }
    }
}
