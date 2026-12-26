// SPDX-License-Identifier: GPL-2.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using System.Threading;
using GameRes;

namespace GARbro.MacEngine;

// Each search runs in a CLI process, separate from the browser's stateful VFS.
internal sealed record ArchiveMatch(string Archive, string Format, int Count, [property: JsonIgnore] long Modified,
    int? Index = null, string Name = null, string Type = null, long? Offset = null, uint? Size = null)
{
    // UI/JSON consumers use Unix milliseconds. Keep full precision in MCP snapshots.
    public long ModifiedUnixMs => new DateTimeOffset(Modified, TimeSpan.Zero).ToUnixTimeMilliseconds();
}

internal sealed class SearchResult
{
    public List<ArchiveMatch> Matches { get; } = [];
    public int Examined { get; set; }
    public int Opened { get; set; }
    public int Skipped { get; set; }
    public bool Truncated { get; set; }
    public List<string> SkippedExamples { get; } = [];
}

internal sealed class ArchiveSearch
{
    private readonly HashSet<string> extensions;
    private static readonly EnumerationOptions Listing = new()
    {
        IgnoreInaccessible = false,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.ReparsePoint | FileAttributes.Device,
    };

    public ArchiveSearch(EngineCore engine)
    {
        extensions = engine.ListFormats("archive").SelectMany(f => f.Extensions)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    internal static string Normalize(string path) => path.Replace('\\', '/').Normalize();

    private static Func<string, bool> Matcher(string query, string mode)
    {
        if (query.Length > 512) throw new ArgumentException("Pattern exceeds 512 characters.");
        if (mode == "literal")
        {
            var term = Normalize(query);
            return name => name.Contains(term, StringComparison.OrdinalIgnoreCase);
        }
        if (mode == "glob")
        {
            // A bare mask can match at any depth. A mask containing a slash is root-relative.
            var glob = Normalize(query);
            var pattern = new StringBuilder(@"\A");
            if (!glob.Contains('/')) pattern.Append(@"(.*/)?");
            for (int i = 0; i < glob.Length; ++i)
            {
                if (glob.AsSpan(i).StartsWith("**/")) { pattern.Append(@"(.*/)?"); i += 2; }
                else if (glob.AsSpan(i).StartsWith("**")) { pattern.Append(".*"); ++i; }
                else if (glob[i] == '*') pattern.Append("[^/]*");
                else if (glob[i] == '?') pattern.Append("[^/]");
                else pattern.Append(Regex.Escape(glob[i].ToString()));
            }
            query = pattern.Append(@"\z").ToString();
        }
        else if (mode != "regex") throw new ArgumentException("Mode must be literal, glob or regex.");

        var regex = new Regex(query, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant |
            RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));
        return regex.IsMatch;
    }

    // Relative lookups in a few plug-ins depend on the archive's parent directory.
    // VFS and this process-wide directory are only touched by the single search worker.
    public static T WithArchive<T>(string path, Func<ArcFile, T> read)
    {
        var saved = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.GetDirectoryName(path)!);
            using var archive = ArcFile.TryOpen(path) ?? throw new InvalidDataException("Unrecognized archive.");
            return read(archive);
        }
        finally { Directory.SetCurrentDirectory(saved); }
    }

    public SearchResult Run(string path, string query, string mode, string type, int limit,
        CancellationToken token, bool scan = false, Action<int, string> progress = null)
    {
        if (type is not (null or "archive" or "audio" or "image" or "script" or "unknown"))
            throw new ArgumentException("Unsupported resource type.");
        if (limit is < 1 or > 10000) throw new ArgumentException("Limit must be between 1 and 10000.");
        var matches = Matcher(query ?? "", mode ?? "literal");
        var result = new SearchResult();
        path = Path.GetFullPath(path);
        bool single = File.Exists(path);
        if (!single && !Directory.Exists(path)) throw new DirectoryNotFoundException(path);
        string root = single ? Path.GetDirectoryName(path)! : path;
        long remainingChars = 4 * 1024 * 1024;

        void Skip(string file)
        {
            ++result.Skipped;
            if (result.SkippedExamples.Count < 5) result.SkippedExamples.Add(Path.GetRelativePath(root, file));
        }

        IEnumerable<string> Walk(string dir, int depth)
        {
            token.ThrowIfCancellationRequested();
            string[] children;
            try { children = Directory.GetFileSystemEntries(dir, "*", Listing); }
            catch (Exception e) when (depth > 0 && e is IOException or UnauthorizedAccessException)
            {
                Skip(dir);
                yield break;
            }
            Array.Sort(children, StringComparer.Ordinal);
            foreach (var child in children)
            {
                token.ThrowIfCancellationRequested();
                // PhysicalFileSystem normalizes Windows separators before opening a path.
                if (child.Contains('\\')) { Skip(child); continue; }
                if (Directory.Exists(child))
                {
                    if (depth >= 16) { Skip(child); continue; }
                    foreach (var nested in Walk(child, depth + 1)) yield return nested;
                }
                else if (extensions.Contains(Path.GetExtension(child).TrimStart('.'))) yield return child;
            }
        }

        bool Add(ArchiveMatch item)
        {
            remainingChars -= item.Archive.Length + (item.Name?.Length ?? 0);
            if (result.Matches.Count >= limit || remainingChars < 0)
            {
                result.Truncated = true;
                return false;
            }
            result.Matches.Add(item);
            return true;
        }

        IEnumerable<string> candidates = single ? new[] { path } : Walk(root, 0);
        foreach (var file in candidates)
        {
            token.ThrowIfCancellationRequested();
            string relative = Path.GetRelativePath(root, file);
            ++result.Examined;
            progress?.Invoke(result.Examined, relative);
            try
            {
                if (file.Contains('\\') || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Unsupported path or symbolic link.");
                long modified = File.GetLastWriteTimeUtc(file).Ticks;
                WithArchive(file, arc =>
                {
                    ++result.Opened;
                    var origin = new ArchiveMatch(relative, arc.Tag, arc.Dir.Count, modified);
                    if (scan) return Add(origin);
                    int index = -1;
                    foreach (var entry in arc.Dir)
                    {
                        ++index;
                        token.ThrowIfCancellationRequested();
                        if (entry is SubDirEntry || string.IsNullOrEmpty(entry.Name)) continue;
                        if (!matches(Normalize(entry.Name))) continue;
                        var kind = string.IsNullOrEmpty(entry.Type) ? EngineCore.GuessType(entry.Name) : entry.Type;
                        if (string.IsNullOrEmpty(kind)) kind = "unknown";
                        if (type != null && kind != type) continue;
                        if (!Add(origin with { Index = index, Name = entry.Name, Type = kind,
                            Offset = entry.Offset, Size = entry.Size })) return false;
                    }
                    return true;
                });
                if (result.Truncated) break;
            }
            catch (Exception ex) when (!single && ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Skip(file);
            }
        }
        return result;
    }
}
