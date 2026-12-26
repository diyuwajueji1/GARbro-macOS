// GARbro-macOS - Serialized, cancelable, bidirectional JSON-RPC server (control/data separated)
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using GameRes;
using GameRes.MacCompat.Parameters;

namespace GARbro.MacEngine
{
    /// <summary>
    /// Runs GARbro VFS operations strictly serialized on one worker thread while keeping
    /// stdin reading, cancellation, and bidirectional ParametersRequest responses independent.
    /// Large media payloads are never Base64-encoded; decoded image/audio files are passed via temp paths.
    /// </summary>
    public sealed class RpcServer
    {
        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        };

        private readonly object m_writeLock = new object();
        private readonly BlockingCollection<QueuedRequest> m_queue = new BlockingCollection<QueuedRequest>();
        private readonly ConcurrentDictionary<string, CancellationTokenSource> m_activeOps = new ConcurrentDictionary<string, CancellationTokenSource>();
        private readonly ConcurrentDictionary<string, TaskCompletionSource<Dictionary<string, string>>> m_pendingParamRequests = new ConcurrentDictionary<string, TaskCompletionSource<Dictionary<string, string>>>();
        private readonly object m_previewLock = new object();
        private CancellationTokenSource m_latestPreviewCts;

        private sealed class QueuedRequest
        {
            public string Id { get; init; }
            public string Method { get; init; }
            public JsonElement Params { get; init; }
            public CancellationTokenSource Cts { get; init; }
        }

        public int Run()
        {
            using var engine = new EngineCore();
            string currentOpId = null;

            engine.InteractiveParameterHandler = (resource, form) =>
            {
                string reqId = Guid.NewGuid().ToString("N");
                var tcs = new TaskCompletionSource<Dictionary<string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
                m_pendingParamRequests[reqId] = tcs;

                SendMessage(new
                {
                    type = "parameters_request",
                    requestId = reqId,
                    opId = currentOpId,
                    form
                });

                try
                {
                    // Wait until SwiftUI replies or active operation is canceled
                    if (currentOpId != null && m_activeOps.TryGetValue(currentOpId, out var opCts))
                    {
                        using var reg = opCts.Token.Register(() => tcs.TrySetResult(null));
                        return tcs.Task.GetAwaiter().GetResult();
                    }
                    return tcs.Task.GetAwaiter().GetResult();
                }
                finally
                {
                    m_pendingParamRequests.TryRemove(reqId, out _);
                }
            };

            // Dedicated single worker thread for serialized global VFS access
            var workerThread = new Thread(() =>
            {
                foreach (var req in m_queue.GetConsumingEnumerable())
                {
                    if (req.Cts.IsCancellationRequested)
                    {
                        SendError(req.Id, "Operation canceled.", "canceled");
                        m_activeOps.TryRemove(req.Id, out _);
                        req.Cts.Dispose();
                        continue;
                    }

                    currentOpId = req.Id;
                    try
                    {
                        object result = Dispatch(engine, req.Id, req.Method, req.Params, req.Cts.Token);
                        SendResponse(req.Id, result);
                    }
                    catch (OperationCanceledException)
                    {
                        SendError(req.Id, "Operation canceled.", "canceled");
                    }
                    catch (Exception ex)
                    {
                        SendError(req.Id, ex.Message, ex.GetType().Name);
                    }
                    finally
                    {
                        currentOpId = null;
                        m_activeOps.TryRemove(req.Id, out _);
                        req.Cts.Dispose();
                    }
                }
            })
            {
                IsBackground = false,
                Name = "GARbro-VFS-Worker"
            };
            workerThread.Start();

            // Emit ready handshake immediately
            SendMessage(new { type = "ready", status = engine.Status });

            // Independent stdin reader loop (never blocks on archive/VFS work)
            string line;
            while ((line = Console.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    string msgType = root.TryGetProperty("type", out var tp) ? tp.GetString() : "request";

                    if (msgType == "cancel")
                    {
                        string targetId = root.TryGetProperty("id", out var idp) ? idp.GetString() : null;
                        if (!string.IsNullOrEmpty(targetId) && m_activeOps.TryGetValue(targetId, out var cts))
                            cts.Cancel();
                        continue;
                    }

                    if (msgType == "parameters_response")
                    {
                        string reqId = root.TryGetProperty("requestId", out var ridp) ? ridp.GetString() : null;
                        bool accepted = root.TryGetProperty("accepted", out var accp) && accp.GetBoolean();
                        if (!string.IsNullOrEmpty(reqId) && m_pendingParamRequests.TryGetValue(reqId, out var tcs))
                        {
                            if (!accepted)
                            {
                                tcs.TrySetResult(null);
                            }
                            else
                            {
                                var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                                if (root.TryGetProperty("values", out var vp) && vp.ValueKind == JsonValueKind.Object)
                                {
                                    foreach (var prop in vp.EnumerateObject())
                                        dict[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                                            ? prop.Value.GetString()
                                            : prop.Value.ToString();
                                }
                                tcs.TrySetResult(dict);
                            }
                        }
                        continue;
                    }

                    if (msgType == "shutdown")
                        break;

                    string id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : Guid.NewGuid().ToString("N");
                    string method = root.TryGetProperty("method", out var mEl) ? mEl.GetString() : "";
                    JsonElement parms = root.TryGetProperty("params", out var pEl) ? pEl.Clone() : default;

                    var reqCts = new CancellationTokenSource();
                    m_activeOps[id] = reqCts;

                    // Cancel any stale in-flight or queued preview when a newer preview arrives
                    if (method == "preview")
                    {
                        lock (m_previewLock)
                        {
                            try { m_latestPreviewCts?.Cancel(); } catch { }
                            m_latestPreviewCts = reqCts;
                        }
                    }

                    m_queue.Add(new QueuedRequest { Id = id, Method = method, Params = parms, Cts = reqCts });
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[RPC parse error] {ex.Message}");
                }
            }

            // Shutdown cleanly
            foreach (var kv in m_activeOps)
                try { kv.Value.Cancel(); } catch { }
            foreach (var kv in m_pendingParamRequests)
                kv.Value.TrySetResult(null);
            m_queue.CompleteAdding();
            workerThread.Join();
            return 0;
        }

        private object Dispatch(EngineCore engine, string opId, string method, JsonElement p, CancellationToken ct)
        {
            switch (method)
            {
                case "status":
                case "ping":
                    return engine.Status;

                case "navigate":
                    return engine.NavigateToPath(GetString(p, "path"));

                case "refresh":
                    return engine.Refresh();

                case "restore":
                    return engine.RestoreLocation(GetStringList(p, "location"));

                case "enter":
                    return engine.EnterEntry(GetString(p, "name"));

                case "go_up":
                    return engine.GoUp();

                case "pop_depth":
                    return engine.PopToDepth(GetInt(p, "depth", 0));

                case "list":
                    return engine.GetCurrentListing();

                case "preview":
                    return engine.PreviewEntry(GetString(p, "name"), GetString(p, "encoding") ?? "auto", ct);

                case "extract":
                {
                    var opts = new ExtractOptionsDto
                    {
                        OutputDirectory = GetString(p, "outputDirectory"),
                        SessionId = GetString(p, "sessionId") ?? throw new InvalidOperationException("Refresh the archive before extracting."),
                        ConversionOnly = GetBool(p, "conversionOnly", false),
                        EntryNames = GetStringList(p, "entries"),
                        ConvertImageFormat = GetString(p, "convertImageFormat"),
                        ConvertAudioFormat = GetString(p, "convertAudioFormat"),
                        PreserveStructure = GetBool(p, "preserveStructure", true),
                        Overwrite = GetBool(p, "overwrite", false),
                    };
                    return engine.ExtractFromCurrentVfs(opts, (cur, total, item, msg) =>
                    {
                        SendMessage(new { type = "progress", id = opId, current = cur, total, item, message = msg });
                    }, ct);
                }

                case "convert":
                {
                    string outPath = engine.ConvertFile(GetString(p, "inputPath"), GetString(p, "outputPath"), GetString(p, "format"), ct);
                    return new { outputPath = outPath };
                }

                case "formats":
                    return engine.ListFormats(
                        GetString(p, "type"),
                        GetBool(p, "writableOnly", false),
                        GetString(p, "search"));

                case "get_creation_form":
                    return engine.GetCreationForm(GetString(p, "formatTag"));

                case "create_archive":
                {
                    string outArc = GetString(p, "outputPath");
                    string formatTag = GetString(p, "formatTag");
                    var files = GetStringList(p, "inputs") ?? new List<string>();
                    var options = GetStringDict(p, "options");
                    int packed = engine.CreateArchive(outArc, formatTag, files, options, (cur, total, item, msg) =>
                    {
                        SendMessage(new { type = "progress", id = opId, current = cur, total, item, message = msg });
                    }, ct);
                    return new { outputPath = outArc, count = packed };
                }

                case "get_settings":
                    return engine.GetSettings();

                case "set_setting":
                    return new { updated = engine.SetSetting(GetString(p, "name"), GetString(p, "value")) };

                default:
                    throw new NotSupportedException($"Unknown RPC method: {method}");
            }
        }

        private void SendResponse(string id, object result)
        {
            SendMessage(new { type = "response", id, ok = true, result });
        }

        private void SendError(string id, string error, string errorCode)
        {
            SendMessage(new { type = "response", id, ok = false, error, errorCode });
        }

        private void SendMessage(object payload)
        {
            string json = JsonSerializer.Serialize(payload, JsonOpts);
            lock (m_writeLock)
            {
                Console.Out.WriteLine(json);
                Console.Out.Flush();
            }
        }

        private static string GetString(JsonElement p, string key) =>
            p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;

        private static bool GetBool(JsonElement p, string key, bool fallback) =>
            p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var v) &&
            (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
                ? v.GetBoolean()
                : fallback;

        private static int GetInt(JsonElement p, string key, int fallback) =>
            p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var v) && v.TryGetInt32(out int val)
                ? val
                : fallback;

        private static List<string> GetStringList(JsonElement p, string key)
        {
            if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(key, out var v))
                return null;
            // Only an omitted selection means "all". Malformed requests must never expand scope.
            if (v.ValueKind != JsonValueKind.Array)
                throw new ArgumentException($"{key} must be an array.");
            var list = new List<string>();
            foreach (var item in v.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                    throw new ArgumentException($"{key} must contain only strings.");
                list.Add(item.GetString());
            }
            return list;
        }

        private static Dictionary<string, string> GetStringDict(JsonElement p, string key)
        {
            if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.Object)
                return null;
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in v.EnumerateObject())
                dict[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : prop.Value.ToString();
            return dict;
        }
    }
}
