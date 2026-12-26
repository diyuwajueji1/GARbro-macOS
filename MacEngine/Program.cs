// GARbro-macOS - Entrypoint for garbro-cli and JSON-RPC engine server
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace GARbro.MacEngine
{
    internal static class Program
    {
        internal static string Version => typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

            if (args is ["--version"])
            {
                Console.WriteLine($"garbro-cli {Version}");
                return 0;
            }

            if (args is ["--mcp", ..]) return McpServer.Run(args);

            if (args is ["--server"])
            {
                // Keep stdout strictly clean for NDJSON protocol; route Trace diagnostics to stderr
                Trace.Listeners.Clear();
                Trace.Listeners.Add(new TextWriterTraceListener(Console.Error));
                var server = new RpcServer();
                return server.Run();
            }

            return CliHandler.Run(args);
        }
    }
}
