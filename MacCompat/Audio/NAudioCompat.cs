// GARbro-macOS - Cross-platform NAudio compatibility layer (MIT/GPLv2-compatible: NAudio.Core + NLayer)
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.IO;
using System.Runtime.InteropServices;
using NLayer;

namespace NAudio.Wave
{
    /// <summary>
    /// Pure C# PCM conversion stream replacing Windows ACM WaveFormatConversionStream.
    /// Supports Mu-Law (0x07), A-Law (0x06), IEEE Float (0x03), IMA/DVI-ADPCM (0x11), MS-ADPCM (0x02).
    /// </summary>
    public class WaveFormatConversionStream : WaveStream
    {
        private readonly WaveFormat m_targetFormat;
        private readonly MemoryStream m_pcm;

        public override WaveFormat WaveFormat => m_targetFormat;
        public override long Length => m_pcm.Length;
        public override long Position
        {
            get => m_pcm.Position;
            set => m_pcm.Position = value;
        }

        private WaveFormatConversionStream(WaveFormat targetFormat, byte[] pcmBytes)
        {
            m_targetFormat = targetFormat;
            m_pcm = new MemoryStream(pcmBytes, writable: false);
        }

        public override int Read(byte[] buffer, int offset, int count) => m_pcm.Read(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                m_pcm.Dispose();
            base.Dispose(disposing);
        }

        public static WaveStream CreatePcmStream(WaveStream sourceStream)
        {
            var wf = sourceStream.WaveFormat;
            if (wf.Encoding == WaveFormatEncoding.Pcm)
                return sourceStream;

            byte[] raw = ReadAllBytes(sourceStream);
            var targetFmt = new WaveFormat(wf.SampleRate, 16, wf.Channels);

            byte[] pcm = wf.Encoding switch
            {
                WaveFormatEncoding.MuLaw => DecodeMuLaw(raw),
                WaveFormatEncoding.ALaw => DecodeALaw(raw),
                WaveFormatEncoding.IeeeFloat => DecodeIeeeFloat(raw, wf.BitsPerSample),
                WaveFormatEncoding.DviAdpcm => DecodeImaAdpcm(raw, wf),
                WaveFormatEncoding.Adpcm => DecodeMsAdpcm(raw, wf),
                _ => throw new NotSupportedException($"Unsupported WAV encoding for PCM conversion: {wf.Encoding}")
            };

            return new WaveFormatConversionStream(targetFmt, pcm);
        }

        private static byte[] ReadAllBytes(Stream stream)
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        private static byte[] DecodeMuLaw(byte[] input)
        {
            var output = new byte[input.Length * 2];
            for (int i = 0; i < input.Length; i++)
            {
                int u = ~input[i] & 0xFF;
                int sign = u & 0x80;
                int exp = (u >> 4) & 0x07;
                int mant = u & 0x0F;
                int sample = ((mant << 3) + 0x84) << exp;
                sample -= 0x84;
                short s = (short)(sign != 0 ? -sample : sample);
                output[i * 2] = (byte)(s & 0xFF);
                output[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }
            return output;
        }

        private static byte[] DecodeALaw(byte[] input)
        {
            var output = new byte[input.Length * 2];
            for (int i = 0; i < input.Length; i++)
            {
                int a = input[i] ^ 0x55;
                int sign = a & 0x80;
                int exp = (a >> 4) & 0x07;
                int mant = a & 0x0F;
                int sample = exp == 0 ? ((mant << 4) + 8) : (((mant << 4) + 0x108) << (exp - 1));
                short s = (short)(sign != 0 ? sample : -sample);
                output[i * 2] = (byte)(s & 0xFF);
                output[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }
            return output;
        }

        private static byte[] DecodeIeeeFloat(byte[] input, int bitsPerSample)
        {
            if (bitsPerSample == 32)
            {
                int count = input.Length / 4;
                var output = new byte[count * 2];
                for (int i = 0; i < count; i++)
                {
                    float f = Math.Clamp(BitConverter.ToSingle(input, i * 4), -1.0f, 1.0f);
                    short s = (short)Math.Round(f * 32767.0f);
                    output[i * 2] = (byte)(s & 0xFF);
                    output[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
                }
                return output;
            }
            throw new NotSupportedException($"Unsupported IEEE Float bit depth: {bitsPerSample}");
        }

        private static readonly int[] ImaIndexTable = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };
        private static readonly int[] ImaStepTable =
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31,
            34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
            157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658,
            724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024,
            3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
            15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
        };

        private static short StepIma(int nibble, ref int predictor, ref int stepIdx)
        {
            int step = ImaStepTable[stepIdx];
            int diff = step >> 3;
            if ((nibble & 1) != 0) diff += step >> 2;
            if ((nibble & 2) != 0) diff += step >> 1;
            if ((nibble & 4) != 0) diff += step;
            predictor = (nibble & 8) != 0 ? predictor - diff : predictor + diff;
            predictor = Math.Clamp(predictor, short.MinValue, short.MaxValue);
            stepIdx = Math.Clamp(stepIdx + ImaIndexTable[nibble & 0x0F], 0, 88);
            return (short)predictor;
        }

        private static byte[] DecodeImaAdpcm(byte[] input, WaveFormat wf)
        {
            int channels = Math.Max(1, wf.Channels);
            int blockAlign = Math.Max(4 * channels, wf.BlockAlign);
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            int pos = 0;
            while (pos + 4 * channels <= input.Length)
            {
                int blockEnd = Math.Min(input.Length, pos + blockAlign);
                var pred = new int[channels];
                var idx = new int[channels];
                for (int c = 0; c < channels; c++)
                {
                    pred[c] = BitConverter.ToInt16(input, pos);
                    idx[c] = Math.Clamp((int)input[pos + 2], 0, 88);
                    pos += 4;
                    bw.Write((short)pred[c]);
                }

                if (channels == 1)
                {
                    while (pos < blockEnd)
                    {
                        byte b = input[pos++];
                        bw.Write(StepIma(b & 0x0F, ref pred[0], ref idx[0]));
                        bw.Write(StepIma((b >> 4) & 0x0F, ref pred[0], ref idx[0]));
                    }
                }
                else
                {
                    // Interleaved 4-byte (8 sample) chunks per channel
                    var chSamples = new short[channels, 8];
                    while (pos + 4 * channels <= blockEnd)
                    {
                        for (int c = 0; c < channels; c++)
                        {
                            for (int i = 0; i < 4; i++)
                            {
                                byte b = input[pos++];
                                chSamples[c, i * 2] = StepIma(b & 0x0F, ref pred[c], ref idx[c]);
                                chSamples[c, i * 2 + 1] = StepIma((b >> 4) & 0x0F, ref pred[c], ref idx[c]);
                            }
                        }
                        for (int s = 0; s < 8; s++)
                            for (int c = 0; c < channels; c++)
                                bw.Write(chSamples[c, s]);
                    }
                    pos = blockEnd;
                }
            }
            return ms.ToArray();
        }

        private static readonly int[] MsAdaptationTable = { 230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230 };
        private static readonly int[] MsAdaptCoeff1 = { 256, 512, 0, 192, 240, 460, 392 };
        private static readonly int[] MsAdaptCoeff2 = { 0, -256, 0, 64, 0, -208, -232 };

        private static byte[] DecodeMsAdpcm(byte[] input, WaveFormat wf)
        {
            int channels = Math.Max(1, wf.Channels);
            int blockAlign = Math.Max(7 * channels, wf.BlockAlign);
            int[] coeff1 = MsAdaptCoeff1;
            int[] coeff2 = MsAdaptCoeff2;
            if (wf is AdpcmWaveFormat adpcm && adpcm.Coefficients != null && adpcm.Coefficients.Length >= 2)
            {
                int n = adpcm.Coefficients.Length / 2;
                coeff1 = new int[n];
                coeff2 = new int[n];
                for (int i = 0; i < n; i++)
                {
                    coeff1[i] = adpcm.Coefficients[i * 2];
                    coeff2[i] = adpcm.Coefficients[i * 2 + 1];
                }
            }

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            int pos = 0;
            while (pos + 7 * channels <= input.Length)
            {
                int blockEnd = Math.Min(input.Length, pos + blockAlign);
                var c1 = new int[channels];
                var c2 = new int[channels];
                var delta = new int[channels];
                var samp1 = new int[channels];
                var samp2 = new int[channels];

                for (int c = 0; c < channels; c++)
                {
                    int p = Math.Clamp((int)input[pos++], 0, coeff1.Length - 1);
                    c1[c] = coeff1[p];
                    c2[c] = coeff2[p];
                }
                for (int c = 0; c < channels; c++) { delta[c] = BitConverter.ToInt16(input, pos); pos += 2; }
                for (int c = 0; c < channels; c++) { samp1[c] = BitConverter.ToInt16(input, pos); pos += 2; }
                for (int c = 0; c < channels; c++) { samp2[c] = BitConverter.ToInt16(input, pos); pos += 2; }

                for (int c = 0; c < channels; c++) bw.Write((short)samp2[c]);
                for (int c = 0; c < channels; c++) bw.Write((short)samp1[c]);

                int ch = 0;
                while (pos < blockEnd)
                {
                    byte b = input[pos++];
                    for (int nibIdx = 0; nibIdx < 2; nibIdx++)
                    {
                        int nibble = nibIdx == 0 ? (b >> 4) & 0x0F : (b & 0x0F);
                        int signedNibble = (nibble & 8) != 0 ? nibble - 16 : nibble;
                        int predictor = ((samp1[ch] * c1[ch]) + (samp2[ch] * c2[ch])) / 256 + signedNibble * delta[ch];
                        predictor = Math.Clamp(predictor, short.MinValue, short.MaxValue);
                        samp2[ch] = samp1[ch];
                        samp1[ch] = predictor;
                        delta[ch] = Math.Max(16, (MsAdaptationTable[nibble] * delta[ch]) / 256);
                        bw.Write((short)predictor);
                        ch = (ch + 1) % channels;
                    }
                }
            }
            return ms.ToArray();
        }
    }

    /// <summary>
    /// Pure C# cross-platform Mp3FileReader powered by NLayer (MIT).
    /// </summary>
    public class Mp3FileReader : WaveStream
    {
        private readonly MpegFile m_mpeg;
        private readonly WaveFormat m_pcmFormat;
        private readonly Mp3WaveFormat m_mp3Format;
        private readonly long m_pcmLength;
        private long m_pcmPosition;
        private float[] m_floatBuf = new float[4096];

        public Mp3WaveFormat Mp3WaveFormat => m_mp3Format;
        public override WaveFormat WaveFormat => m_pcmFormat;
        public override long Length => m_pcmLength;

        public override long Position
        {
            get => m_pcmPosition;
            set
            {
                long sampleFrameSize = m_pcmFormat.Channels * 2L;
                long clamped = Math.Clamp(value, 0, m_pcmLength);
                clamped -= clamped % sampleFrameSize;
                m_mpeg.Position = clamped * 2; // NLayer Position is in 32-bit float bytes
                m_pcmPosition = clamped;
            }
        }

        public Mp3FileReader(Stream inputStream)
        {
            m_mpeg = new MpegFile(inputStream);
            m_pcmFormat = new WaveFormat(m_mpeg.SampleRate, 16, m_mpeg.Channels);
            double secs = m_mpeg.Duration.TotalSeconds;
            int bitRate = (secs > 0.01 && inputStream.CanSeek)
                ? (int)Math.Clamp((inputStream.Length * 8.0) / secs, 8000, 512000)
                : 128000;
            m_mp3Format = new Mp3WaveFormat(m_mpeg.SampleRate, m_mpeg.Channels, 0, bitRate);
            m_pcmLength = m_mpeg.Length / 2; // float32 -> int16 halves byte count
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int samplesRequested = count / 2;
            if (samplesRequested <= 0) return 0;
            if (m_floatBuf.Length < samplesRequested)
                m_floatBuf = new float[samplesRequested];

            int samplesRead = m_mpeg.ReadSamples(m_floatBuf, 0, samplesRequested);
            int dst = offset;
            for (int i = 0; i < samplesRead; i++)
            {
                float f = Math.Clamp(m_floatBuf[i], -1.0f, 1.0f);
                short s = (short)Math.Round(f * 32767.0f);
                buffer[dst++] = (byte)(s & 0xFF);
                buffer[dst++] = (byte)((s >> 8) & 0xFF);
            }
            int bytesRead = samplesRead * 2;
            m_pcmPosition += bytesRead;
            return bytesRead;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                m_mpeg.Dispose();
            base.Dispose(disposing);
        }
    }

    public class MediaFoundationReader : WaveStream
    {
        public class MediaFoundationReaderSettings
        {
            public bool RequestFloatOutput { get; set; }
            public bool SingleReaderObject { get; set; }
            public bool RepositionInRead { get; set; }
        }

        protected WaveFormat m_waveFormat = new WaveFormat(44100, 16, 2);
        protected long m_length;
        protected long m_position;

        public override WaveFormat WaveFormat => m_waveFormat;
        public override long Length => m_length;
        public override long Position
        {
            get => m_position;
            set => m_position = value;
        }

        protected MediaFoundationReader() { }

        public override int Read(byte[] buffer, int offset, int count) => 0;

        protected virtual NAudio.MediaFoundation.IMFSourceReader CreateReader(MediaFoundationReaderSettings settings) =>
            throw new PlatformNotSupportedException("Windows Media Foundation (WMA) is not available on macOS.");
    }

    public class StreamMediaFoundationReader : MediaFoundationReader
    {
        private readonly Stream m_stream;

        public StreamMediaFoundationReader(Stream stream, MediaFoundationReaderSettings settings = null)
        {
            m_stream = stream;
            throw new PlatformNotSupportedException("Windows Media Foundation (WMA) decoding requires Windows Media Foundation.");
        }
    }
}

namespace NAudio.MediaFoundation
{
    public interface IMFSourceReader
    {
        int GetPresentationAttribute(int dwStreamIndex, Guid guidAttribute, IntPtr pvarAttribute);
    }

    public static class MediaFoundationInterop
    {
        public const int MF_SOURCE_READER_MEDIASOURCE = unchecked((int)0xFFFFFFFF);
    }

    public static class MediaFoundationAttributes
    {
        public static readonly Guid MF_PD_DURATION = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    }

    public static class MediaFoundationErrors
    {
        public const int MF_E_ATTRIBUTENOTFOUND = unchecked((int)0xC00D36E6);
    }
}

namespace NAudio.CoreAudioApi.Interfaces
{
    [StructLayout(LayoutKind.Sequential)]
    public struct PropVariant
    {
        public short vt;
        public short wReserved1;
        public short wReserved2;
        public short wReserved3;
        public long hVal;
        public object Value => hVal;
        public void Clear() { }
        public static void Clear(IntPtr ptr)
        {
            if (ptr != IntPtr.Zero)
                Marshal.FreeHGlobal(ptr);
        }
    }
}

namespace NAudio.Utils
{
    public static class MarshalHelpers
    {
        public static int SizeOf<T>() => Marshal.SizeOf<T>();
        public static T PtrToStructure<T>(IntPtr ptr) => Marshal.PtrToStructure<T>(ptr);
        public static IntPtr StructureToPtr<T>(T value) where T : struct
        {
            IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf<T>());
            Marshal.StructureToPtr(value, ptr, false);
            return ptr;
        }
    }
}
