// SPDX-License-Identifier: GPL-2.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

namespace GARbro.MacEngine;

// The host selects the roots at launch. A tool call cannot add roots, choose a
// destination name or overwrite an existing file. One worker owns the snapshot.
internal sealed class McpTools
{
    private const int PageSize = 40;
    private const long OutputLimit = 256L * 1024 * 1024;
    private readonly EngineCore engine;
    private readonly ArchiveSearch search;
    private readonly string root, output;
    private SearchResult snapshot;
    private string snapshotId;
    internal readonly Dictionary<string, object> Definitions = new();
    private readonly Dictionary<string, string[]> fields = new();

    public McpTools(EngineCore engine, string directory, string destination)
    {
        this.engine = engine;
        search = new ArchiveSearch(engine);
        root = ResolveRoot(directory);
        if (destination != null)
        {
            output = ResolveRoot(destination);
            if (Within(root, output) || Within(output, root))
                throw new ArgumentException("Input and output directories must be separate.");
        }
        var path = new { type = "string", description = "Path relative to the configured root. Defaults to the root." };
        var query = new { type = "string", minLength = 1, maxLength = 512 };
        var mode = new { type = "string", @enum = new[] { "literal", "glob", "regex" } };
        var type = new { type = "string", @enum = new[] { "audio", "image", "script", "archive", "unknown" } };
        var snapshot = new { type = "string" };
        var offset = new { type = "integer", minimum = 0 };
        Define("garbro_formats", "List installed format handlers. Filter by name or extension.", new { query, offset });
        Define("garbro_scan", "Find recognized archives in a folder. Returns a new snapshot.", new { path });
        Define("garbro_search", "Find entries across archives by name, path or type. Supply query or type. Replaces the previous snapshot.",
            new { path, query, mode, type });
        Define("garbro_inspect", "List entries of one archive by relative path. Replaces the previous snapshot.",
            new { path }, "path");
        Define("garbro_page", "Read more results from the current snapshot using nextOffset.", new { snapshot, offset }, "snapshot", "offset");
        if (output != null)
            Define("garbro_extract", "Extract one result from search or inspect by its row. Writes a new file in the configured output folder (256 MiB maximum).",
                new { snapshot, row = offset }, "snapshot", "row");
    }

    private void Define(string name, string description, object properties, params string[] required)
    {
        fields.Add(name, properties.GetType().GetProperties().Select(p => p.Name).ToArray());
        Definitions.Add(name, new
        {
            name, description,
            inputSchema = new { type = "object", properties, required, additionalProperties = false },
            annotations = new { readOnlyHint = name != "garbro_extract", destructiveHint = false, openWorldHint = false }
        });
    }

    private static bool Within(string a, string b) =>
        (a.Normalize() + "/").StartsWith(b.Normalize() + "/", StringComparison.OrdinalIgnoreCase);

    private static string ResolveRoot(string path)
    {
        var full = new DirectoryInfo(Path.GetFullPath(path));
        if (!full.Exists || full.Parent == null || full.FullName.Contains('\\'))
            throw new ArgumentException("Choose an existing directory other than the filesystem root.");
        // Resolve e.g. /tmp -> /private/tmp before comparing the two configured roots.
        string current = full.Root.FullName;
        foreach (var part in full.FullName.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var dir = new DirectoryInfo(Path.Combine(current, part));
            current = dir.ResolveLinkTarget(true)?.FullName ?? dir.FullName;
        }
        if (current == "/") throw new ArgumentException("The filesystem root cannot be used.");
        return Path.TrimEndingDirectorySeparator(current);
    }

    private string Input(string relative)
    {
        if (ResolveRoot(root) != root) throw new IOException("Input root has changed.");
        if (relative == ".") return root;
        if (relative.Contains('\\') || Path.IsPathRooted(relative))
            throw new ArgumentException("Use a relative path.");
        string path = root;
        foreach (string part in relative.Split('/'))
        {
            if (part is "" or "." or "..") throw new ArgumentException("Invalid path component.");
            path = Path.Combine(path, part);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("Symbolic links are not followed.");
        }
        return path;
    }

    internal object Call(string name, JsonElement args, CancellationToken token, Action<int, string> progress)
    {
        if (args.ValueKind != JsonValueKind.Object || args.EnumerateObject().Any(p => !fields[name].Contains(p.Name)))
            throw new ArgumentException("Unexpected tool arguments.");
        string Text(string key, string fallback = null)
        {
            if (!args.TryGetProperty(key, out var value)) return fallback;
            if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
                throw new ArgumentException($"Expected a nonempty {key}.");
            return value.GetString();
        }
        int Number(string key, int fallback = -1)
        {
            if (!args.TryGetProperty(key, out var value) && fallback >= 0) return fallback;
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var n) || n < 0)
                throw new ArgumentException($"Expected a nonnegative {key}.");
            return n;
        }

        if (name == "garbro_formats")
        {
            int start = Number("offset", 0);
            var formats = engine.ListFormats(search: Text("query"));
            var page = formats.Skip(start).Take(PageSize).Select(f => new { f.Type, f.Tag, f.Extensions, f.CanWrite });
            return new { total = formats.Count, entries = page,
                nextOffset = start < formats.Count - PageSize ? (int?)(start + PageSize) : null };
        }
        if (name is "garbro_page" or "garbro_extract")
        {
            if (snapshot == null || Text("snapshot") != snapshotId)
                throw new ArgumentException("Expired or unknown snapshot. Repeat the search.");
            return name == "garbro_page" ? Page(Number("offset")) : Extract(Number("row"), token);
        }

        var path = Input(Text("path", "."));
        if (name == "garbro_inspect" && !File.Exists(path))
            throw new ArgumentException("Specify one archive file.");
        string query = Text("query"), type = Text("type");
        if (name == "garbro_search" && query == null && type == null)
            throw new ArgumentException("Supply query or type.");
        var result = search.Run(path, query, Text("mode"), type, 5000, token, name == "garbro_scan", progress);
        // Store root-relative names even when a subdirectory or a single file was requested.
        var prefix = File.Exists(path) ? Path.GetDirectoryName(path)! : path;
        string Rebase(string p) => Path.GetRelativePath(root, Path.Combine(prefix, p));
        for (int i = 0; i < result.Matches.Count; ++i)
        {
            var hit = result.Matches[i];
            result.Matches[i] = hit with { Archive = Rebase(hit.Archive) };
        }
        for (int i = 0; i < result.SkippedExamples.Count; ++i)
            result.SkippedExamples[i] = Rebase(result.SkippedExamples[i]);
        token.ThrowIfCancellationRequested();
        snapshot = result;
        snapshotId = Guid.NewGuid().ToString("N");
        return Page(0);
    }

    private object Page(int start)
    {
        var list = snapshot.Matches;
        if (start > list.Count) throw new ArgumentException("Offset outside this snapshot.");
        var results = list.Skip(start).Take(PageSize).Select((hit, i) => new
        {
            row = start + i, hit.Archive, hit.Format, hit.Count, hit.Name, hit.Type, hit.Size
        }).ToArray();
        return new
        {
            snapshot = snapshotId, snapshot.Examined, snapshot.Opened, snapshot.Skipped, snapshot.SkippedExamples,
            snapshot.Truncated, total = list.Count, results,
            nextOffset = start + results.Length < list.Count ? (int?)(start + results.Length) : null
        };
    }

    private object Extract(int row, CancellationToken token)
    {
        if (output == null || row >= snapshot.Matches.Count || snapshot.Matches[row].Index == null)
            throw new ArgumentException("Select one search or inspect result.");
        var hit = snapshot.Matches[row];
        string path = Input(hit.Archive);
        if (File.GetLastWriteTimeUtc(path).Ticks != hit.Modified || ResolveRoot(output) != output)
            throw new IOException("Source or destination changed. Repeat the search.");
        return ArchiveSearch.WithArchive(path, arc =>
        {
            var entry = arc.Dir.ElementAtOrDefault(hit.Index.Value);
            if (arc.Tag != hit.Format || entry == null || entry.Name != hit.Name ||
                entry.Size != hit.Size || entry.Offset != hit.Offset)
                throw new IOException("Entry changed. Repeat the search.");

            // Never use an archive-provided path as a physical filename.
            var id = Guid.NewGuid().ToString("N");
            string temp = Path.Combine(output, "." + id + ".partial");
            string extension = Path.GetExtension(ArchiveSearch.Normalize(hit.Name)).ToLowerInvariant();
            if (extension is not (".txt" or ".ks" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".tga" or
                ".webp" or ".ogg" or ".wav" or ".mp3" or ".flac" or ".opus")) extension = ".bin";
            string file = Path.Combine(output, id + extension);
            using var source = arc.OpenEntry(entry);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long bytes = 0;
            var buffer = new byte[65536];
            if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            using var target = new FileStream(temp, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            });
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    int n = source.Read(buffer);
                    if (n == 0) break;
                    if ((bytes += n) > OutputLimit) throw new IOException("Output exceeds 256 MiB.");
                    hash.AppendData(buffer, 0, n);
                    target.Write(buffer, 0, n);
                }
                var expected = hash.GetHashAndReset();
                target.Flush(flushToDisk: true);
                target.Position = 0;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    int n = target.Read(buffer);
                    if (n == 0) break;
                    hash.AppendData(buffer, 0, n);
                }
                if (!hash.GetHashAndReset().SequenceEqual(expected))
                    throw new IOException("Output verification failed.");
                token.ThrowIfCancellationRequested();
                File.Move(temp, file);
                return new { hit.Name, file, bytes, sha256 = Convert.ToHexString(expected).ToLowerInvariant() };
            }
            catch { File.Delete(temp); throw; }
        });
    }
}
