// GARbro-macOS - Pure C# Windows BMP/DIB codec (handles non-standard game DIBs)
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameRes.MacCompat.Imaging
{
    internal static class BmpCodec
    {
        public static BitmapSource Decode(Stream stream)
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            byte[] data = ms.ToArray();
            if (data.Length < 26 || data[0] != (byte)'B' || data[1] != (byte)'M')
                throw new InvalidDataException("Invalid BMP header.");

            uint pixelOffset = BitConverter.ToUInt32(data, 10);
            uint dibSize = BitConverter.ToUInt32(data, 14);

            int width, height, bpp;
            uint compression = 0;
            uint colorsUsed = 0;
            int paletteOffset = 14 + (int)dibSize;
            int paletteEntrySize = 4;
            uint rMask = 0, gMask = 0, bMask = 0, aMask = 0;

            if (dibSize == 12)
            {
                width = BitConverter.ToUInt16(data, 18);
                height = BitConverter.ToUInt16(data, 20);
                bpp = BitConverter.ToUInt16(data, 24);
                paletteEntrySize = 3;
            }
            else if (dibSize >= 40 && 14 + dibSize <= data.Length)
            {
                width = BitConverter.ToInt32(data, 18);
                height = BitConverter.ToInt32(data, 22);
                bpp = BitConverter.ToUInt16(data, 28);
                compression = BitConverter.ToUInt32(data, 30);
                colorsUsed = BitConverter.ToUInt32(data, 46);
                if ((compression == 3 || compression == 6) && dibSize >= 52 && 14 + 52 <= data.Length)
                {
                    rMask = BitConverter.ToUInt32(data, 54);
                    gMask = BitConverter.ToUInt32(data, 58);
                    bMask = BitConverter.ToUInt32(data, 62);
                    if (dibSize >= 56 && 14 + 56 <= data.Length)
                        aMask = BitConverter.ToUInt32(data, 66);
                }
                else if (compression == 3 && paletteOffset + 12 <= data.Length)
                {
                    rMask = BitConverter.ToUInt32(data, paletteOffset);
                    gMask = BitConverter.ToUInt32(data, paletteOffset + 4);
                    bMask = BitConverter.ToUInt32(data, paletteOffset + 8);
                    paletteOffset += 12;
                }
            }
            else
            {
                throw new InvalidDataException($"Unsupported BMP DIB header size: {dibSize}");
            }

            bool topDown = height < 0;
            int absHeight = Math.Abs(height);
            if (width <= 0 || absHeight <= 0)
                throw new InvalidDataException("Invalid BMP dimensions.");

            BitmapPalette palette = null;
            if (bpp <= 8)
            {
                int palCount = colorsUsed > 0 ? (int)colorsUsed : (1 << bpp);
                int maxPal = Math.Max(0, ((int)pixelOffset - paletteOffset) / paletteEntrySize);
                if (maxPal > 0 && maxPal < palCount)
                    palCount = maxPal;
                var colors = new Color[Math.Max(1, palCount)];
                for (int i = 0; i < palCount && paletteOffset + (i + 1) * paletteEntrySize <= data.Length; i++)
                {
                    int o = paletteOffset + i * paletteEntrySize;
                    colors[i] = Color.FromRgb(data[o + 2], data[o + 1], data[o]);
                }
                palette = new BitmapPalette(colors);
            }

            if (compression == 1 && bpp == 8) // BI_RLE8
            {
                var pixels = DecodeRle8(data, (int)pixelOffset, width, absHeight);
                return BitmapSource.Create(width, absHeight, 96, 96, PixelFormats.Indexed8, palette, pixels, width);
            }
            if (compression == 2 && bpp == 4) // BI_RLE4
            {
                int dstStride = (width + 1) / 2;
                var pixels = DecodeRle4(data, (int)pixelOffset, width, absHeight, dstStride);
                return BitmapSource.Create(width, absHeight, 96, 96, PixelFormats.Indexed4, palette, pixels, dstStride);
            }

            int srcStride = (((width * bpp) + 31) / 32) * 4;

            if (compression == 3 || compression == 6) // BI_BITFIELDS / BI_ALPHABITFIELDS
            {
                var bgra = new byte[width * absHeight * 4];
                bool hasAlpha = aMask != 0;
                for (int y = 0; y < absHeight; y++)
                {
                    int srcY = topDown ? y : (absHeight - 1 - y);
                    int srcRow = (int)pixelOffset + srcY * srcStride;
                    int dstRow = y * width * 4;
                    for (int x = 0; x < width; x++)
                    {
                        uint px = 0;
                        if (bpp == 16 && srcRow + x * 2 + 1 < data.Length)
                            px = BitConverter.ToUInt16(data, srcRow + x * 2);
                        else if (bpp == 32 && srcRow + x * 4 + 3 < data.Length)
                            px = BitConverter.ToUInt32(data, srcRow + x * 4);
                        bgra[dstRow + x * 4] = ExtractMasked(px, bMask);
                        bgra[dstRow + x * 4 + 1] = ExtractMasked(px, gMask);
                        bgra[dstRow + x * 4 + 2] = ExtractMasked(px, rMask);
                        bgra[dstRow + x * 4 + 3] = hasAlpha ? ExtractMasked(px, aMask) : (byte)255;
                    }
                }
                return BitmapSource.Create(width, absHeight, 96, 96,
                    hasAlpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, bgra, width * 4);
            }

            PixelFormat fmt = bpp switch
            {
                1 => PixelFormats.Indexed1,
                4 => PixelFormats.Indexed4,
                8 => PixelFormats.Indexed8,
                16 => PixelFormats.Bgr555,
                24 => PixelFormats.Bgr24,
                32 => PixelFormats.Bgr32,
                _ => throw new InvalidDataException($"Unsupported BMP bit depth: {bpp}")
            };

            int dstRowBytes = PixelConverter.CalcRowBytes(width, bpp);
            var outBuf = new byte[dstRowBytes * absHeight];
            for (int y = 0; y < absHeight; y++)
            {
                int srcY = topDown ? y : (absHeight - 1 - y);
                int srcOff = (int)pixelOffset + srcY * srcStride;
                int dstOff = y * dstRowBytes;
                int avail = Math.Min(dstRowBytes, data.Length - srcOff);
                if (avail > 0 && srcOff >= 0)
                    Buffer.BlockCopy(data, srcOff, outBuf, dstOff, avail);
            }

            return BitmapSource.Create(width, absHeight, 96, 96, fmt, palette, outBuf, dstRowBytes);
        }

        private static byte ExtractMasked(uint value, uint mask)
        {
            if (mask == 0) return 0;
            int shift = 0;
            while (((mask >> shift) & 1) == 0 && shift < 32) shift++;
            uint maxVal = mask >> shift;
            uint v = (value & mask) >> shift;
            return maxVal == 0 ? (byte)0 : (byte)((v * 255 + maxVal / 2) / maxVal);
        }

        private static byte[] DecodeRle8(byte[] data, int pos, int width, int height)
        {
            var dst = new byte[width * height];
            int x = 0, y = height - 1;
            while (pos + 1 < data.Length && y >= 0)
            {
                byte count = data[pos++];
                byte val = data[pos++];
                if (count > 0)
                {
                    for (int i = 0; i < count && x < width; i++)
                        dst[y * width + x++] = val;
                }
                else
                {
                    if (val == 0) { x = 0; y--; }
                    else if (val == 1) break;
                    else if (val == 2 && pos + 1 < data.Length)
                    {
                        x += data[pos++];
                        y -= data[pos++];
                    }
                    else
                    {
                        for (int i = 0; i < val && pos < data.Length && x < width; i++)
                            dst[y * width + x++] = data[pos++];
                        if ((val & 1) != 0 && pos < data.Length) pos++;
                    }
                }
            }
            return dst;
        }

        private static byte[] DecodeRle4(byte[] data, int pos, int width, int height, int stride)
        {
            var dst = new byte[stride * height];
            int x = 0, y = height - 1;
            void SetPx(int px, int py, int idx)
            {
                if (px < 0 || px >= width || py < 0 || py >= height) return;
                int off = py * stride + (px >> 1);
                if ((px & 1) == 0) dst[off] = (byte)((dst[off] & 0x0F) | ((idx & 0x0F) << 4));
                else dst[off] = (byte)((dst[off] & 0xF0) | (idx & 0x0F));
            }

            while (pos + 1 < data.Length && y >= 0)
            {
                byte count = data[pos++];
                byte val = data[pos++];
                if (count > 0)
                {
                    int hi = (val >> 4) & 0x0F, lo = val & 0x0F;
                    for (int i = 0; i < count && x < width; i++)
                        SetPx(x++, y, (i & 1) == 0 ? hi : lo);
                }
                else
                {
                    if (val == 0) { x = 0; y--; }
                    else if (val == 1) break;
                    else if (val == 2 && pos + 1 < data.Length)
                    {
                        x += data[pos++];
                        y -= data[pos++];
                    }
                    else
                    {
                        int bytesRead = (val + 1) / 2;
                        for (int i = 0; i < val && x < width; i++)
                        {
                            int b = pos + (i >> 1) < data.Length ? data[pos + (i >> 1)] : 0;
                            SetPx(x++, y, (i & 1) == 0 ? (b >> 4) : (b & 0x0F));
                        }
                        pos += bytesRead;
                        if ((bytesRead & 1) != 0) pos++;
                    }
                }
            }
            return dst;
        }

        public static void Encode(Stream output, BitmapSource source)
        {
            int w = source.PixelWidth;
            int h = source.PixelHeight;

            PixelFormat targetFmt = source.Format;
            BitmapSource src = source;
            if (targetFmt != PixelFormats.Bgr24 && targetFmt != PixelFormats.Bgr32 &&
                targetFmt != PixelFormats.Bgra32 && targetFmt != PixelFormats.Indexed8)
            {
                targetFmt = source.Format.HasAlpha ? PixelFormats.Bgra32 : PixelFormats.Bgr24;
                src = new FormatConvertedBitmap(source, targetFmt, null, 0);
            }

            int bpp = targetFmt.BitsPerPixel;
            int rowStride = (((w * bpp) + 31) / 32) * 4;
            int palEntries = (targetFmt == PixelFormats.Indexed8 && src.Palette != null) ? Math.Min(256, src.Palette.Colors.Count) : 0;
            int palBytes = palEntries * 4;
            int pixelOffset = 54 + palBytes;
            int imageSize = rowStride * h;
            int fileSize = pixelOffset + imageSize;

            using var bw = new BinaryWriter(output, System.Text.Encoding.ASCII, leaveOpen: true);
            // BITMAPFILEHEADER (14 bytes)
            bw.Write((byte)'B');
            bw.Write((byte)'M');
            bw.Write(fileSize);
            bw.Write(0);
            bw.Write(pixelOffset);

            // BITMAPINFOHEADER (40 bytes)
            bw.Write(40);
            bw.Write(w);
            bw.Write(h); // bottom-up standard BMP
            bw.Write((short)1);
            bw.Write((short)bpp);
            bw.Write(0); // BI_RGB
            bw.Write(imageSize);
            bw.Write((int)Math.Round(src.DpiX / 0.0254));
            bw.Write((int)Math.Round(src.DpiY / 0.0254));
            bw.Write(palEntries);
            bw.Write(0);

            if (palEntries > 0)
            {
                var colors = src.Palette.Colors;
                for (int i = 0; i < palEntries; i++)
                {
                    var c = colors[i];
                    bw.Write(c.B);
                    bw.Write(c.G);
                    bw.Write(c.R);
                    bw.Write((byte)0);
                }
            }

            var row = new byte[rowStride];
            int copyBytes = PixelConverter.CalcRowBytes(w, bpp);
            for (int y = h - 1; y >= 0; y--)
            {
                Array.Clear(row, 0, rowStride);
                Buffer.BlockCopy(src.PixelBuffer, y * src.PixelStride, row, 0, Math.Min(copyBytes, src.PixelStride));
                bw.Write(row);
            }
        }
    }
}
