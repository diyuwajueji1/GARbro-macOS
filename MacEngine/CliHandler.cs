// GARbro-macOS - Command-line interface (garbro-cli) sharing the full GARbro .NET 10 core
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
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

            string cmd = args[0].ToLowerInvariant();
            Arguments rest;
            try
            {
                rest = new Arguments(cmd, args);
            }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return 2;
            }

            try
            {
                using var engine = new EngineCore();
                return cmd switch
                {
                    "search" => RunSearch(engine, rest),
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

        private static int RunStatus(EngineCore engine, Arguments args)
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
            if (s.SchemeLoaded)
            {
                Console.WriteLine($"  Scheme DB       : {s.SchemeSource} v{s.SchemeVersion} ({s.GameFileCount} filename mappings, {s.AppliedSchemeCount} format profiles)");
                if (s.SkippedSchemeTags.Length > 0)
                    Console.WriteLine($"  Skipped profiles: {string.Join(", ", s.SkippedSchemeTags)}");
                if (s.SkippedOptionCount > 0)
                    Console.WriteLine($"  Skipped options : {s.SkippedOptionCount} (unavailable plugin types)");
            }
            else
                Console.WriteLine($"  Scheme DB       : not loaded ({s.SchemeError})");
            Console.WriteLine($"  ImageIO read    : {s.ImageIOReadTypes.Length} UTIs");
            Console.WriteLine($"  ImageIO write   : {s.ImageIOWriteTypes.Length} UTIs");
            return 0;
        }

        private static int RunFormats(EngineCore engine, Arguments args)
        {
            string typeFilter = args.Get("--type");
            string search = args.Get("--search");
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

        private static int RunSearch(EngineCore engine, Arguments args)
        {
            if (args.Positionals.Count != 1 || (args.Get("--query") == null && args.Get("--type") == null))
                throw new ArgumentException("Search requires a folder or archive and --query or --type.");
            int limit = 1000;
            if (args.Get("--limit") is string value && !int.TryParse(value, out limit))
                throw new ArgumentException("Invalid search limit.");
            using var cancel = new CancellationTokenSource();
            void Interrupt(object sender, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                cancel.Cancel();
            }
            Console.CancelKeyPress += Interrupt;
            SearchResult result;
            try
            {
                result = new ArchiveSearch(engine).Run(args.Positionals[0], args.Get("--query"),
                    args.Get("--mode"), args.Get("--type"), limit, cancel.Token);
            }
            catch (OperationCanceledException) { return 130; }
            finally { Console.CancelKeyPress -= Interrupt; }
            if (args.Contains("--json")) Console.WriteLine(JsonSerializer.Serialize(result, JsonOpts));
            else
            {
                foreach (var item in result.Matches)
                    Console.WriteLine($"{item.Archive}\\t{item.Name}\\t{item.Type}\\t{item.Size}");
                Console.Error.WriteLine($"{result.Opened} archive(s), {result.Skipped} skipped, {result.Matches.Count} match(es).");
                if (result.Truncated) Console.Error.WriteLine("Results truncated. Narrow your search or raise --limit.");
            }
            return 0;
        }

        private static int RunList(EngineCore engine, Arguments args)
        {
            ApplyCliParameters(engine, args);
            bool asJson = args.Contains("--json");
            string archive = args.Positionals.FirstOrDefault();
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

        private static int RunExtract(EngineCore engine, Arguments args)
        {
            ApplyCliParameters(engine, args);
            string archive = args.Positionals.FirstOrDefault();
            string outDir = args.Get("--output");
            string convertImg = args.Get("--convert-image");
            string convertAud = args.Get("--convert-audio");
            string filter = args.Get("--filter");
            bool flat = args.Contains("--flat");
            bool overwrite = args.Contains("--overwrite");
            bool asJson = args.Contains("--json");
            var specificEntries = args.Entries;

            if (string.IsNullOrEmpty(archive))
            {
                Console.Error.WriteLine("Usage: garbro-cli extract <archive> [-o <outdir>] [--entry NAME [--entry NAME ...] | --filter GLOB] [--convert-image PNG|BMP|TGA|JPEG|TIFF] [--convert-audio WAV|OGG]");
                return 2;
            }
            if (string.IsNullOrEmpty(outDir))
            {
                outDir = Path.Combine(
                    Path.GetDirectoryName(Path.GetFullPath(archive)) ?? Directory.GetCurrentDirectory(),
                    Path.GetFileNameWithoutExtension(archive) + "_extracted");
            }

            outDir = Path.GetFullPath(outDir);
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

        private static int RunConvert(EngineCore engine, Arguments args)
        {
            ApplyCliParameters(engine, args);
            string input = args.Positionals.FirstOrDefault();
            string output = args.Get("--output");
            string format = args.Get("--format");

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

        private static int RunCreate(EngineCore engine, Arguments args)
        {
            string outArc = args.Positionals.FirstOrDefault();
            string format = args.Get("--format");
            var inputs = args.Positionals.Skip(1).ToList();
            var opts = args.FormatOptions;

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

        private static int RunInfo(EngineCore engine, Arguments args)
        {
            ApplyCliParameters(engine, args);
            string target = args.Positionals.FirstOrDefault();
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

            var preview = engine.PreviewEntry(full, "auto");
            if (asJson)
            {
                // The engine removes its temporary preview files when this command exits.
                preview.FilePath = null;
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

        private static int RunParams(EngineCore engine, Arguments args)
        {
            string tag = args.Positionals.FirstOrDefault();
            bool creation = args.Contains("--creation");
            if (string.IsNullOrEmpty(tag))
            {
                Console.Error.WriteLine("Usage: garbro-cli params <format-tag> [--creation]");
                return 2;
            }
            string canonical = EngineCore.CanonicalFormatTag(tag);
            var fmt = FormatCatalog.Instance.Formats.FirstOrDefault(f => string.Equals(f.Tag, canonical, StringComparison.OrdinalIgnoreCase));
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

        private static int RunSettings(EngineCore engine, Arguments args)
        {
            var fields = args.Positionals;
            if (fields.Count == 3)
            {
                bool ok = engine.SetSetting(fields[1], fields[2]);
                if (args.Contains("--json"))
                    Console.WriteLine(JsonSerializer.Serialize(new { name = fields[1], value = fields[2], updated = ok }, JsonOpts));
                else
                    Console.WriteLine(ok ? $"Updated {fields[1]} = {fields[2]}" : $"Setting not found: {fields[1]}");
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

        private static void ApplyCliParameters(EngineCore engine, Arguments args)
        {
            var dict = args.FormatOptions;
            string scheme = args.Get("--scheme");
            string password = args.Get("--password");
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

        // Parse once, before opening a file. An ignored or misspelled selection
        // option would otherwise turn a partial extraction into a full one.
        private sealed class Arguments
        {
            public List<string> Positionals { get; } = new();
            public List<string> Entries { get; } = new();
            public Dictionary<string, string> FormatOptions { get; } = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> options = new(StringComparer.Ordinal);

            public bool Contains(string name) => options.ContainsKey(name);
            public string Get(string name) => options.GetValueOrDefault(name);

            public Arguments(string cmd, string[] args)
            {
                string[] allowed = cmd switch
                {
                    "status" or "settings" => ["--json"],
                    "search" => ["--json", "--query", "--mode", "--type", "--limit"],
                    "formats" => ["--json", "--type", "--search", "--writable"],
                    "list" or "ls" or "info" => ["--json", "--scheme", "--password", "--option"],
                    "extract" or "x" => ["--json", "--scheme", "--password", "--option", "--output",
                        "--entry", "--filter", "--convert-image", "--convert-audio", "--flat", "--overwrite", "--no-overwrite"],
                    "convert" => ["--scheme", "--password", "--option", "--output", "--format", "--overwrite", "--no-overwrite"],
                    "create" or "pack" => ["--format", "--option"],
                    "params" => ["--creation", "--json"],
                    _ => [],
                };

                bool literal = false;
                for (int i = 1; i < args.Length; ++i)
                {
                    string token = args[i];
                    if (!literal && token == "--")
                    {
                        literal = true;
                        continue;
                    }
                    bool settingValue = cmd == "settings" && Positionals.Count == 2 && Positionals[0] == "set";
                    if (literal || !token.StartsWith('-') || (settingValue && int.TryParse(token, out _)))
                    {
                        if (string.IsNullOrWhiteSpace(token) && !settingValue)
                            throw new ArgumentException("Empty argument.");
                        Positionals.Add(token);
                        continue;
                    }

                    int eq = token.IndexOf('=');
                    string name = eq < 0 ? token : token[..eq];
                    name = name switch { "-o" => "--output", "-f" => "--format", _ => name };
                    if (!allowed.Contains(name))
                        throw new ArgumentException($"Unknown option for {cmd}: {name}");

                    string value = null;
                    if (name is "--json" or "--writable" or "--flat" or "--overwrite" or "--no-overwrite" or "--creation")
                    {
                        if (eq >= 0) throw new ArgumentException($"{name} does not take a value.");
                    }
                    else
                    {
                        if (eq < 0 && (i + 1 == args.Length || args[i + 1].StartsWith('-')))
                            throw new ArgumentException($"Missing value for {name}. Use {name}=VALUE for a value starting with '-'.");
                        value = eq >= 0 ? token[(eq + 1)..] : args[++i];
                        if (string.IsNullOrWhiteSpace(value))
                            throw new ArgumentException($"Missing value for {name}.");
                    }

                    if (name == "--entry")
                        Entries.Add(value);
                    else if (name == "--option")
                    {
                        int separator = value.IndexOf('=');
                        if (separator <= 0 || string.IsNullOrWhiteSpace(value[..separator]))
                            throw new ArgumentException("Expected --option key=value.");
                        if (!FormatOptions.TryAdd(value[..separator].Trim(), value[(separator + 1)..]))
                            throw new ArgumentException("Duplicate --option key.");
                    }
                    else if (!options.TryAdd(name, value))
                        throw new ArgumentException($"Duplicate option: {name}");
                }

                if (Entries.Count > 0 && Contains("--filter"))
                    throw new ArgumentException("Specify either --entry or --filter.");
                if (Contains("--overwrite") && Contains("--no-overwrite"))
                    throw new ArgumentException("Specify either --overwrite or --no-overwrite.");
                if (cmd == "settings")
                {
                    if (Positionals.Count != 0 && (Positionals.Count != 3 || Positionals[0] != "set"))
                        throw new ArgumentException("Usage: garbro-cli settings [set <name> <value>] [--json]");
                }
                else if (cmd is not ("create" or "pack") && Positionals.Count > (cmd is "status" or "formats" ? 0 : 1))
                    throw new ArgumentException($"Too many arguments for {cmd}.");
            }
        }

        private static void PrintUsage()
        {
            Console.WriteLine("garbro-cli — GARbro for macOS (GPL-2.0-only)");
            Console.WriteLine("Usage:");
            Console.WriteLine("  garbro-cli --version");
            Console.WriteLine("  garbro-cli --mcp --root <folder> [--output <separate-folder>]");
            Console.WriteLine("  garbro-cli search <folder-or-archive> [--query Q] [--mode literal|glob|regex] [--type image|audio|script|archive|unknown] [--limit N] [--json]");
            Console.WriteLine("  garbro-cli status [--json]");
            Console.WriteLine("  garbro-cli formats [--type archive|image|audio|script] [--writable] [--search Q] [--json]");
            Console.WriteLine("  garbro-cli list <archive> [--scheme NAME] [--password PW] [--option k=v] [--json]");
            Console.WriteLine("  garbro-cli extract <archive> [-o <outdir>] [--entry NAME [--entry NAME ...] | --filter GLOB]");
            Console.WriteLine("             [--convert-image PNG|BMP|TGA|JPEG|TIFF] [--convert-audio WAV|OGG] [--flat] [--overwrite] [--json]");
            Console.WriteLine("  garbro-cli convert <input> -o <output> [--format PNG|BMP|TGA|JPEG|TIFF|WAV|OGG] [--overwrite]");
            Console.WriteLine("  garbro-cli create <output-archive> --format <TAG> <files-or-dir...> [--option k=v]");
            Console.WriteLine("  garbro-cli info <file> [--json]");
            Console.WriteLine("  garbro-cli params <format-tag> [--creation]");
            Console.WriteLine("  garbro-cli settings [set <name> <value>] [--json]");
            Console.WriteLine("  garbro-cli --server                  Start JSON-RPC daemon for GARbro.app");
            Console.WriteLine("Options accept --name value or --name=value. Use -- before paths starting with a dash.");
        }
    }
}
