// SPDX-License-Identifier: GPL-2.0-only
using System;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace GameRes.Formats
{
    [Export(typeof(AudioFormat))]
    public sealed class WmaAudio : AudioFormat
    {
        public override string Tag => "WMA";
        public override string Description => "Windows Media Audio (requires external FFmpeg)";
        public const uint AsfSignature = 0x75B22630;
        public override uint Signature => AsfSignature;
        public override bool CanWrite => false;

        public override SoundInput TryOpen(IBinaryStream file) =>
            file.Signature == AsfSignature ? Decode(file, CancellationToken.None) : null;

        public static SoundInput Decode(IBinaryStream file, CancellationToken token)
        {
            string executable = Environment.GetEnvironmentVariable("GARBRO_FFMPEG");
            if (string.IsNullOrEmpty(executable))
                executable = File.Exists("/opt/homebrew/bin/ffmpeg") ? "/opt/homebrew/bin/ffmpeg" : "/usr/local/bin/ffmpeg";
            if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable))
                throw new NotSupportedException("WMA requires FFmpeg. Set GARBRO_FFMPEG to its absolute path.");

            // Restrict input to local ASF data. Never interpret an archive entry name as an argument.
            var dir = Directory.CreateTempSubdirectory("garbro-wma-");
            try
            {
                string source = Path.Combine(dir.FullName, "input.asf");
                string result = Path.Combine(dir.FullName, "audio.wav");
                file.Position = 0;
                using (var output = File.Create(source))
                    file.AsStream.CopyToAsync(output, 81920, token).GetAwaiter().GetResult();
                var start = new ProcessStartInfo(executable) {
                    UseShellExecute = false, WorkingDirectory = dir.FullName,
                    ArgumentList = {
                        "-nostdin", "-v", "error", "-protocol_whitelist", "file", "-f", "asf",
                        "-i", source, "-map", "0:a:0", "-map_metadata", "-1", "-c:a", "pcm_s16le", result
                    }
                };
                using var process = Process.Start(start);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                try { process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited) process.Kill();
                    process.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("WMA decoding timed out.");
                }
                if (process.ExitCode != 0) throw new InvalidDataException("FFmpeg could not decode this WMA file.");
                // On macOS the open handle stays readable after its temporary directory is removed.
                var wave = File.OpenRead(result);
                try { return new WmaInput(wave); }
                catch { wave.Dispose(); throw; }
            }
            finally { dir.Delete(recursive: true); }
        }

        private sealed class WmaInput : WaveInput
        {
            public WmaInput(Stream file) : base(file) { }
            public override string SourceFormat => "wma";
        }
    }
}
