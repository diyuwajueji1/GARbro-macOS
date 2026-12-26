// SPDX-License-Identifier: GPL-2.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameRes.MacCompat.Imaging;

namespace GameRes.Formats.MacImaging
{
    // These containers store still images in horizontal strips. ImageIO needs a
    // complete stream to decode, but metadata probes only have the first 32 bytes.
    internal static class WebPSlice
    {
        // ImageIO and the final BitmapSource each retain a copy during decoding.
        public const int MaxEncodedSize = 256 * 1024 * 1024;

        public static bool ValidCanvas (int width, int height)
        {
            return width > 0 && height > 0 && (long)width * height <= 128 * 1024 * 1024;
        }

        public static bool TryGetSize (ReadOnlySpan<byte> data, int length, out int width, out int height)
        {
            width = height = 0;
            if (data.Length < 25 || length > MaxEncodedSize || !data.StartsWith ("RIFF"u8)
                || !data[8..].StartsWith ("WEBP"u8))
                return false;
            long end = 8L + BinaryPrimitives.ReadUInt32LittleEndian (data[4..]);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian (data[16..]);
            if (end > length || 20L + size + (size & 1) > end)
                return false;

            var chunk = data[12..16];
            if (chunk.SequenceEqual ("VP8L"u8))
            {
                if (size < 5 || data[20] != 0x2F || (data[24] & 0xE0) != 0)
                    return false;
                uint bits = BinaryPrimitives.ReadUInt32LittleEndian (data[21..]);
                width = 1 + (int)(bits & 0x3FFF);
                height = 1 + (int)((bits >> 14) & 0x3FFF);
            }
            else if (data.Length >= 30 && size >= 10 && chunk.SequenceEqual ("VP8 "u8))
            {
                if ((data[20] & 1) != 0 || data[23] != 0x9D || data[24] != 1 || data[25] != 0x2A)
                    return false;
                width = BinaryPrimitives.ReadUInt16LittleEndian (data[26..]) & 0x3FFF;
                height = BinaryPrimitives.ReadUInt16LittleEndian (data[28..]) & 0x3FFF;
            }
            else if (data.Length >= 30 && size == 10 && chunk.SequenceEqual ("VP8X"u8))
            {
                if ((data[20] & 2) != 0) // Animated WebP is not a single strip.
                    return false;
                width = 1 + (data[24] | data[25] << 8 | data[26] << 16);
                height = 1 + (data[27] | data[28] << 8 | data[29] << 16);
            }
            else
                return false;
            return width <= 16384 && height <= 16384 && ValidCanvas (width, height);
        }

        public static int CopyTo (byte[] data, byte[] output, int stride, int x, int y, int maxHeight)
        {
            if (!TryGetSize (data, data.Length, out int width, out int height)
                || x < 0 || y < 0 || x > stride / 4 - width || height > maxHeight
                || y > output.Length / stride - height)
                throw new InvalidFormatException ("Invalid WebP strip dimensions.");
            try
            {
                using var input = new MemoryStream (data, false);
                var frames = ImageIOBridge.DecodeFrames (input, BitmapCreateOptions.IgnoreColorProfile);
                if (frames.Count != 1 || frames[0].PixelWidth != width || frames[0].PixelHeight != height)
                    throw new InvalidFormatException ("Unexpected WebP frame size or count.");
                BitmapSource bitmap = frames[0];
                // ImageIOBridge returns straight BGRA for alpha images. Converting
                // only other formats also makes opaque BGR frames fully opaque.
                if (bitmap.Format != PixelFormats.Bgra32)
                    bitmap = new FormatConvertedBitmap (bitmap, PixelFormats.Bgra32, null, 0);
                bitmap.CopyPixels (output, stride, y * stride + x * 4);
                return height;
            }
            catch (Exception e) when (e is InvalidDataException || e is InvalidOperationException || e is ArgumentException)
            {
                throw new InvalidFormatException ("WebP strip decoding failed: " + e.Message);
            }
        }
    }
}
