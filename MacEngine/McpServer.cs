// SPDX-License-Identifier: GPL-2.0-only
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace GARbro.MacEngine;

// Local stdio only. The reader remains available for cancellations while a single
// bounded worker uses the core's process-global format registry and filesystem.
internal sealed class McpServer(McpTools tools, TextWriter output)
{
    private const string Modern = "2026-07-28";
    private static readonly string[] Legacy = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
    private const string Namespace = "io.modelcontextprotocol/";
    private static readonly JsonElement Empty = JsonSerializer.SerializeToElement(new { });
    private static readonly object Info = new { name = "garbro-macos", version = Program.Version };
    private static readonly object Capabilities = new { tools = new { } };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private readonly object gate = new();
    private readonly Dictionary<string, CancellationTokenSource> pending = [];
    private bool initialized;

    internal static int Run(string[] args)
    {
        if (args is not ["--mcp", "--root", _] and not ["--mcp", "--root", _, "--output", _])
        {
            Console.Error.WriteLine("Usage: garbro-cli --mcp --root <folder> [--output <separate-folder>]");
            return 2;
        }
        var protocol = Console.Out;
        Console.SetOut(Console.Error);
        try
        {
            using var engine = new EngineCore();
            var handlers = new McpTools(engine, args[2], args.Length == 5 ? args[4] : null);
            new McpServer(handlers, protocol).Listen();
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    private static JsonElement Get(JsonElement data, string key) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var result) ? result : default;

    private static string String(JsonElement data, string key) =>
        Get(data, key) is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

    private void Write(object message)
    {
        lock (gate) output.WriteLine(JsonSerializer.Serialize(message, Json));
    }

    private void Error(JsonElement id, int code, string message, object data = null)
    {
        // JSON-RPC requires an explicit null ID on a parse error.
        Write(new { jsonrpc = "2.0", id = id.ValueKind == JsonValueKind.Undefined ? EmptyNull : id, error = new { code, message, data } });
    }
    private static readonly JsonElement EmptyNull = JsonSerializer.SerializeToElement<object>(null);

    private void Listen()
    {
        using var queue = new BlockingCollection<(JsonElement Request, CancellationToken Token)>(8);
        var worker = Task.Run(() =>
        {
            foreach (var (request, token) in queue.GetConsumingEnumerable())
            {
                var id = request.GetProperty("id");
                try { if (!token.IsCancellationRequested) Dispatch(request, id, token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception e)
                {
                    lock (gate) if (!token.IsCancellationRequested) Error(id, -32603, e.Message);
                }
                finally
                {
                    lock (gate) if (pending.Remove(id.GetRawText(), out var cts)) cts.Dispose();
                }
            }
        });
        while (Console.ReadLine() is string line)
        {
            JsonElement request;
            try
            {
                if (line.Length > 128 * 1024) throw new JsonException();
                request = JsonSerializer.Deserialize<JsonElement>(line);
            }
            catch (JsonException) { Error(default, -32700, "Invalid or oversized JSON."); continue; }

            var id = Get(request, "id");
            string method = String(request, "method");
            if (String(request, "jsonrpc") != "2.0" || method == null)
            {
                Error(default, -32600, "Invalid JSON-RPC request.");
                continue;
            }
            if (id.ValueKind == JsonValueKind.Undefined)
            {
                var target = Get(Get(request, "params"), "requestId");
                if (method == "notifications/cancelled" && target.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                {
                    lock (gate) if (pending.TryGetValue(target.GetRawText(), out var cts)) cts.Cancel();
                }
                continue;
            }
            if (id.ValueKind is not (JsonValueKind.Number or JsonValueKind.String))
            {
                Error(default, -32600, "Invalid request ID.");
                continue;
            }
            lock (gate)
            {
                var key = id.GetRawText();
                if (pending.ContainsKey(key)) { Error(id, -32600, "Duplicate request ID."); continue; }
                var cts = new CancellationTokenSource();
                pending.Add(key, cts);
                if (!queue.TryAdd((request, cts.Token)))
                {
                    pending.Remove(key);
                    cts.Dispose();
                    Error(id, -32000, "Request queue full.");
                }
            }
        }
        queue.CompleteAdding();
        if (!worker.Wait(500))
        {
            lock (gate) foreach (var pendingCall in pending.Values) pendingCall.Cancel();
            worker.GetAwaiter().GetResult();
        }
    }

    private void Dispatch(JsonElement request, JsonElement id, CancellationToken token)
    {
        var method = String(request, "method");
        var p = Get(request, "params");
        var meta = Get(p, "_meta");
        var version = String(meta, Namespace + "protocolVersion");
        void Reply(object result)
        {
            lock (gate) if (!token.IsCancellationRequested) Write(new { jsonrpc = "2.0", id, result });
        }
        if (version != null && version != Modern)
        {
            Error(id, -32022, "Unsupported protocol version", new { supported = new[] { Modern }, requested = version });
            return;
        }
        switch (method)
        {
            case "initialize":
                var legacy = String(p, "protocolVersion");
                if (legacy == null) { Error(id, -32602, "Missing protocolVersion."); return; }
                initialized = true;
                Reply(new { protocolVersion = Array.IndexOf(Legacy, legacy) >= 0 ? legacy : Legacy[0],
                    capabilities = Capabilities, serverInfo = Info });
                return;
            case "server/discover":
                Reply(new { resultType = "complete", supportedVersions = new[] { Modern },
                    capabilities = Capabilities, _meta = new Dictionary<string, object> { [Namespace + "serverInfo"] = Info },
                    ttlMs = 0, cacheScope = "private" });
                return;
            case "ping": Reply(new { resultType = "complete" }); return;
        }
        if (!initialized && version == null) { Error(id, -32600, "Initialize first or send protocol metadata."); return; }
        if (method == "tools/list")
        {
            Reply(new { resultType = "complete", tools = tools.Definitions.Values, ttlMs = 0, cacheScope = "private" });
            return;
        }
        if (method != "tools/call") { Error(id, -32601, "Unknown method."); return; }
        var name = String(p, "name");
        if (name == null || !tools.Definitions.ContainsKey(name)) { Error(id, -32602, "Unknown tool."); return; }

        var progressToken = Get(meta, "progressToken");
        void Progress(int n, string path)
        {
            if (progressToken.ValueKind is not (JsonValueKind.String or JsonValueKind.Number) || (n > 1 && n % 25 != 0)) return;
            lock (gate) if (!token.IsCancellationRequested)
                Write(new { jsonrpc = "2.0", method = "notifications/progress", @params = new { progressToken, progress = n, message = path } });
        }
        try
        {
            var args = Get(p, "arguments");
            object value = tools.Call(name, args.ValueKind == JsonValueKind.Undefined ? Empty : args, token, Progress);
            Reply(new { resultType = "complete", isError = false, structuredContent = value,
                content = new[] { new { type = "text", text = JsonSerializer.Serialize(value, Json) } } });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Reply(new { resultType = "complete", isError = true, content = new[] { new { type = "text", text = ex.Message } } });
        }
    }
}
