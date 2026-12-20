// SPDX-License-Identifier: GPL-2.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
using GameRes;
using OggVorbisEncoder;

namespace GARbro.MacEngine;

internal static class VorbisWriter
{
    public static void Encode(SoundInput audio, Stream destination, CancellationToken ct)
    {
        var format = audio.Format;
        int channels = format.Channels;
        int bits = format.BitsPerSample;
        bool floating = format.FormatTag == 3 && bits == 32;
        if (channels is < 1 or > 2 || (!floating && (format.FormatTag != 1 || bits is not (8 or 16 or 24 or 32))))
            throw new NotSupportedException("Vorbis output requires mono or stereo PCM.");
        var info = VorbisInfo.InitVariableBitRate(channels, checked((int)format.SamplesPerSecond), 0.5f);
        var stream = new OggStream(Random.Shared.Next());
        void Pages(bool force)
        {
            while (stream.PageOut(out var page, force))
            {
                destination.Write(page.Header);
                destination.Write(page.Body);
            }
        }
        stream.PacketIn(HeaderPacketBuilder.BuildInfoPacket(info));
        stream.PacketIn(HeaderPacketBuilder.BuildCommentsPacket(new Comments()));
        stream.PacketIn(HeaderPacketBuilder.BuildBooksPacket(info));
        Pages(true);
        var state = ProcessingState.Create(info);
        int framesWritten = 0;
        bool firstAudioPacket = true;
        void Drain(bool final = false)
        {
            while (!stream.Finished && state.PacketOut(out var packet))
            {
                // End at the first complete overlap window covering the real input.
                // Vorbis decoders discard the surplus samples using the final granule.
                if (final && packet.GranulePosition >= framesWritten)
                    packet = new OggPacket(packet.PacketData, true, framesWritten, packet.PacketNumber);
                else if (packet.EndOfStream)
                    throw new InvalidDataException("Incomplete Vorbis stream.");
                stream.PacketIn(packet);
                // Give decoders an explicit zero-position page for the priming packet.
                Pages(firstAudioPacket);
                firstAudioPacket = false;
            }
        }
        const int frames = 512;
        int bytes = bits / 8;
        var buffer = new byte[frames * channels * bytes];
        var samples = Enumerable.Range(0, channels).Select(_ => new float[frames]).ToArray();
        int count;
        while ((count = audio.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            if (count % (channels * bytes) != 0) throw new InvalidDataException("Incomplete PCM frame.");
            int n = count / channels / bytes;
            for (int i = 0; i < n; i++)
                for (int c = 0; c < channels; c++)
                {
                    var p = buffer.AsSpan((i * channels + c) * bytes, bytes);
                    samples[c][i] = bits switch
                    {
                        8 => (p[0] - 128) / 128f,
                        16 => BinaryPrimitives.ReadInt16LittleEndian(p) / 32768f,
                        24 => ((p[2] << 24) | (p[1] << 16) | (p[0] << 8)) / 2147483648f,
                        _ when floating => BinaryPrimitives.ReadSingleLittleEndian(p),
                        _ => BinaryPrimitives.ReadInt32LittleEndian(p) / 2147483648f
                    };
                }
            framesWritten = checked(framesWritten + n);
            state.WriteData(samples, n);
            Drain();
        }
        if (framesWritten == 0) throw new InvalidDataException("No audio samples.");
        // Version 1.2.2 can end up to half a long window early, even for
        // single-packet clips. Supply lookahead, without counting it as audio.
        const int lookahead = 4096;
        state.WriteData(Enumerable.Range(0, channels).Select(_ => new float[lookahead]).ToArray(), lookahead);
        state.WriteEndOfStream();
        Drain(final: true);
        if (!stream.Finished) throw new InvalidDataException("Missing final Vorbis packet.");
        Pages(true);
    }
}
