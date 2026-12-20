// GARbro-macOS - Minimal cross-platform WPF BitmapSource/WriteableBitmap/RenderTargetBitmap shim
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace System.Windows.Media.Imaging
{
    public class BitmapSource : ImageSource
    {
        internal byte[] PixelBuffer;
        internal int PixelStride;

        public virtual int PixelWidth { get; protected set; }
        public virtual int PixelHeight { get; protected set; }
        public virtual double DpiX { get; protected set; } = 96.0;
        public virtual double DpiY { get; protected set; } = 96.0;
        public virtual PixelFormat Format { get; protected set; }
        public virtual BitmapPalette Palette { get; protected set; }

        public override double Width => DpiX > 0 ? PixelWidth * 96.0 / DpiX : PixelWidth;
        public override double Height => DpiY > 0 ? PixelHeight * 96.0 / DpiY : PixelHeight;

        protected BitmapSource() { }

        internal BitmapSource(int width, int height, double dpiX, double dpiY,
            PixelFormat format, BitmapPalette palette, byte[] pixels, int stride)
        {
            InitializeBuffer(width, height, dpiX, dpiY, format, palette, pixels, stride);
        }

        protected void InitializeBuffer(int width, int height, double dpiX, double dpiY,
            PixelFormat format, BitmapPalette palette, byte[] pixels, int stride)
        {
            if (width < 0 || height < 0)
                throw new ArgumentOutOfRangeException(nameof(width));
            PixelWidth = width;
            PixelHeight = height;
            DpiX = dpiX > 0 ? dpiX : 96.0;
            DpiY = dpiY > 0 ? dpiY : 96.0;
            Format = format;
            Palette = palette;
            PixelStride = stride;
            PixelBuffer = pixels ?? Array.Empty<byte>();
        }

        public static BitmapSource Create(int pixelWidth, int pixelHeight, double dpiX, double dpiY,
            PixelFormat pixelFormat, BitmapPalette palette, Array pixels, int stride)
        {
            if (pixels == null)
                throw new ArgumentNullException(nameof(pixels));
            int byteLen = Buffer.ByteLength(pixels);
            int minRowBytes = PixelConverter.CalcRowBytes(pixelWidth, pixelFormat.BitsPerPixel);
            if (stride < minRowBytes)
                stride = minRowBytes;
            int needed = stride * pixelHeight;
            var copy = new byte[needed];
            int toCopy = Math.Min(byteLen, needed);
            if (toCopy > 0)
                Buffer.BlockCopy(pixels, 0, copy, 0, toCopy);
            return new BitmapSource(pixelWidth, pixelHeight, dpiX, dpiY, pixelFormat, palette, copy, stride);
        }

        public static BitmapSource Create(int pixelWidth, int pixelHeight, double dpiX, double dpiY,
            PixelFormat pixelFormat, BitmapPalette palette, IntPtr buffer, int bufferSize, int stride)
        {
            int minRowBytes = PixelConverter.CalcRowBytes(pixelWidth, pixelFormat.BitsPerPixel);
            if (stride < minRowBytes)
                stride = minRowBytes;
            int needed = stride * pixelHeight;
            var copy = new byte[needed];
            int toCopy = Math.Min(bufferSize, needed);
            if (toCopy > 0 && buffer != IntPtr.Zero)
                Marshal.Copy(buffer, copy, 0, toCopy);
            return new BitmapSource(pixelWidth, pixelHeight, dpiX, dpiY, pixelFormat, palette, copy, stride);
        }

        public virtual void CopyPixels(Array pixels, int stride, int offset)
        {
            CopyPixels(Int32Rect.Empty, pixels, stride, offset);
        }

        public virtual void CopyPixels(Int32Rect sourceRect, Array pixels, int stride, int offset)
        {
            if (pixels == null)
                throw new ArgumentNullException(nameof(pixels));
            if (PixelWidth == 0 || PixelHeight == 0)
                return;

            Int32Rect rect = sourceRect.IsEmpty
                ? new Int32Rect(0, 0, PixelWidth, PixelHeight)
                : sourceRect;

            int elemSize = Buffer.ByteLength(pixels) / Math.Max(1, pixels.Length);
            int byteOffset = offset * elemSize;
            int bpp = Format.BitsPerPixel;
            int maxBytes = Buffer.ByteLength(pixels);

            if (bpp >= 8 && (bpp & 7) == 0)
            {
                int bytesPerPixel = bpp / 8;
                int rowBytes = rect.Width * bytesPerPixel;
                for (int y = 0; y < rect.Height; y++)
                {
                    int srcY = rect.Y + y;
                    if (srcY < 0 || srcY >= PixelHeight) continue;
                    int srcOff = srcY * PixelStride + rect.X * bytesPerPixel;
                    int dstOff = byteOffset + y * stride;
                    int availSrc = PixelBuffer.Length - srcOff;
                    int availDst = maxBytes - dstOff;
                    int count = Math.Min(rowBytes, Math.Min(availSrc, availDst));
                    if (count > 0)
                        Buffer.BlockCopy(PixelBuffer, srcOff, pixels, dstOff, count);
                }
            }
            else
            {
                // Sub-byte pixel formats (1, 2, 4 bpp)
                int rowBytes = PixelConverter.CalcRowBytes(rect.Width, bpp);
                if (rect.X == 0 || ((rect.X * bpp) & 7) == 0)
                {
                    int xByte = (rect.X * bpp) / 8;
                    for (int y = 0; y < rect.Height; y++)
                    {
                        int srcY = rect.Y + y;
                        if (srcY < 0 || srcY >= PixelHeight) continue;
                        int srcOff = srcY * PixelStride + xByte;
                        int dstOff = byteOffset + y * stride;
                        int count = Math.Min(rowBytes, Math.Min(PixelBuffer.Length - srcOff, maxBytes - dstOff));
                        if (count > 0)
                            Buffer.BlockCopy(PixelBuffer, srcOff, pixels, dstOff, count);
                    }
                }
                else
                {
                    // Bit-unaligned sub-byte crop
                    byte[] rowBuf = new byte[rowBytes];
                    int mask = (1 << bpp) - 1;
                    int pxPerByte = 8 / bpp;
                    for (int y = 0; y < rect.Height; y++)
                    {
                        int srcY = rect.Y + y;
                        if (srcY < 0 || srcY >= PixelHeight) continue;
                        Array.Clear(rowBuf, 0, rowBuf.Length);
                        int srcRow = srcY * PixelStride;
                        for (int x = 0; x < rect.Width; x++)
                        {
                            int sx = rect.X + x;
                            int sByte = srcRow + (sx / pxPerByte);
                            int sShift = 8 - bpp - ((sx % pxPerByte) * bpp);
                            int val = (PixelBuffer[sByte] >> sShift) & mask;
                            int dByte = x / pxPerByte;
                            int dShift = 8 - bpp - ((x % pxPerByte) * bpp);
                            rowBuf[dByte] |= (byte)(val << dShift);
                        }
                        int dstOff = byteOffset + y * stride;
                        int count = Math.Min(rowBytes, maxBytes - dstOff);
                        if (count > 0)
                            Buffer.BlockCopy(rowBuf, 0, pixels, dstOff, count);
                    }
                }
            }
        }

        public virtual void CopyPixels(Int32Rect sourceRect, IntPtr buffer, int bufferSize, int stride)
        {
            if (buffer == IntPtr.Zero || PixelWidth == 0 || PixelHeight == 0)
                return;
            var tmp = new byte[bufferSize];
            CopyPixels(sourceRect, tmp, stride, 0);
            Marshal.Copy(tmp, 0, buffer, bufferSize);
        }

        public byte[] ToBgra32Pixels() => PixelConverter.ToBgra32(this);
    }

    public class BitmapFrame : BitmapSource
    {
        public BitmapMetadata Metadata { get; }
        public BitmapDecoder Decoder { get; }

        internal BitmapFrame(BitmapSource source, BitmapMetadata metadata = null, BitmapDecoder decoder = null)
        {
            if (source != null)
            {
                InitializeBuffer(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY,
                    source.Format, source.Palette, source.PixelBuffer, source.PixelStride);
            }
            Metadata = metadata;
            Decoder = decoder;
        }

        public static BitmapFrame Create(BitmapSource source) => new BitmapFrame(source);

        public static BitmapFrame Create(BitmapSource source, BitmapSource thumbnail,
            BitmapMetadata metadata, System.Collections.ObjectModel.ReadOnlyCollection<object> colorContexts)
        {
            return new BitmapFrame(source, metadata);
        }
    }

    public class FormatConvertedBitmap : BitmapSource, ISupportInitialize
    {
        public BitmapSource Source { get; set; }
        public PixelFormat DestinationFormat { get; set; }
        public BitmapPalette DestinationPalette { get; set; }
        public double AlphaThreshold { get; set; }

        public FormatConvertedBitmap() { }

        public FormatConvertedBitmap(BitmapSource source, PixelFormat destinationFormat,
            BitmapPalette destinationPalette, double alphaThreshold)
        {
            Source = source;
            DestinationFormat = destinationFormat;
            DestinationPalette = destinationPalette;
            AlphaThreshold = alphaThreshold;
            Apply();
        }

        public void BeginInit() { }

        public void EndInit() => Apply();

        private void Apply()
        {
            if (Source == null)
                throw new InvalidOperationException("FormatConvertedBitmap.Source is null.");
            var (pixels, stride, palette) = PixelConverter.Convert(Source, DestinationFormat, DestinationPalette);
            InitializeBuffer(Source.PixelWidth, Source.PixelHeight, Source.DpiX, Source.DpiY,
                DestinationFormat, palette, pixels, stride);
        }
    }

    public class WriteableBitmap : BitmapSource
    {
        private GCHandle m_pinned;
        private bool m_isPinned;

        public IntPtr BackBuffer
        {
            get
            {
                EnsurePinned();
                return m_pinned.AddrOfPinnedObject();
            }
        }

        public int BackBufferStride => PixelStride;

        public WriteableBitmap(int pixelWidth, int pixelHeight, double dpiX, double dpiY,
            PixelFormat pixelFormat, BitmapPalette palette)
        {
            int stride = PixelConverter.CalcRowBytes(pixelWidth, pixelFormat.BitsPerPixel);
            var buf = new byte[stride * pixelHeight];
            InitializeBuffer(pixelWidth, pixelHeight, dpiX, dpiY, pixelFormat, palette, buf, stride);
        }

        public WriteableBitmap(BitmapSource source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            var copy = new byte[source.PixelBuffer.Length];
            Buffer.BlockCopy(source.PixelBuffer, 0, copy, 0, copy.Length);
            InitializeBuffer(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY,
                source.Format, source.Palette, copy, source.PixelStride);
        }

        private void EnsurePinned()
        {
            if (!m_isPinned && PixelBuffer != null && PixelBuffer.Length > 0)
            {
                m_pinned = GCHandle.Alloc(PixelBuffer, GCHandleType.Pinned);
                m_isPinned = true;
            }
        }

        public void Lock() => EnsurePinned();

        public void Unlock()
        {
            // Keep buffer pinned until GC/finalization or next reallocation?
            // Keeping pinned during Lock..Unlock avoids dangling pointers while releasing on Unlock.
            if (m_isPinned)
            {
                m_pinned.Free();
                m_isPinned = false;
            }
        }

        public void AddDirtyRect(Int32Rect dirtyRect) { }

        public void WritePixels(Int32Rect sourceRect, Array pixels, int stride, int offset)
        {
            WritePixels(sourceRect, pixels, stride, sourceRect.X, sourceRect.Y, offset);
        }

        public void WritePixels(Int32Rect sourceRect, Array pixels, int stride, int destinationX, int destinationY)
        {
            WritePixels(sourceRect, pixels, stride, destinationX, destinationY, 0);
        }

        private void WritePixels(Int32Rect rect, Array pixels, int stride, int dstX, int dstY, int offset)
        {
            if (pixels == null || rect.Width <= 0 || rect.Height <= 0)
                return;
            int bpp = Format.BitsPerPixel;
            int elemSize = Buffer.ByteLength(pixels) / Math.Max(1, pixels.Length);
            int byteOffset = offset * elemSize;
            int srcMax = Buffer.ByteLength(pixels);

            if (bpp >= 8 && (bpp & 7) == 0)
            {
                int bytesPerPixel = bpp / 8;
                for (int y = 0; y < rect.Height; y++)
                {
                    int ty = dstY + y;
                    if (ty < 0 || ty >= PixelHeight) continue;
                    int sxStart = 0;
                    int txStart = dstX;
                    int copyW = rect.Width;
                    if (txStart < 0) { sxStart -= txStart; copyW += txStart; txStart = 0; }
                    if (txStart + copyW > PixelWidth) copyW = PixelWidth - txStart;
                    if (copyW <= 0) continue;

                    int srcOff = byteOffset + y * stride + sxStart * bytesPerPixel;
                    int dstOff = ty * PixelStride + txStart * bytesPerPixel;
                    int count = Math.Min(copyW * bytesPerPixel, Math.Min(srcMax - srcOff, PixelBuffer.Length - dstOff));
                    if (count > 0)
                        Buffer.BlockCopy(pixels, srcOff, PixelBuffer, dstOff, count);
                }
            }
            else
            {
                int rowBytes = PixelConverter.CalcRowBytes(rect.Width, bpp);
                int xByte = (dstX * bpp) / 8;
                for (int y = 0; y < rect.Height; y++)
                {
                    int ty = dstY + y;
                    if (ty < 0 || ty >= PixelHeight) continue;
                    int srcOff = byteOffset + y * stride;
                    int dstOff = ty * PixelStride + xByte;
                    int count = Math.Min(rowBytes, Math.Min(srcMax - srcOff, PixelBuffer.Length - dstOff));
                    if (count > 0)
                        Buffer.BlockCopy(pixels, srcOff, PixelBuffer, dstOff, count);
                }
            }
        }

        public void WritePixels(Int32Rect sourceRect, IntPtr buffer, int bufferSize, int stride)
        {
            if (buffer == IntPtr.Zero || bufferSize <= 0) return;
            var tmp = new byte[bufferSize];
            Marshal.Copy(buffer, tmp, 0, bufferSize);
            WritePixels(sourceRect, tmp, stride, 0);
        }

        ~WriteableBitmap()
        {
            if (m_isPinned)
            {
                try { m_pinned.Free(); } catch { }
                m_isPinned = false;
            }
        }
    }

    public class CroppedBitmap : BitmapSource, ISupportInitialize
    {
        public BitmapSource Source { get; set; }
        public Int32Rect SourceRect { get; set; }

        public CroppedBitmap() { }

        public CroppedBitmap(BitmapSource source, Int32Rect sourceRect)
        {
            Source = source;
            SourceRect = sourceRect;
            Apply();
        }

        public void BeginInit() { }
        public void EndInit() => Apply();

        private void Apply()
        {
            if (Source == null)
                throw new InvalidOperationException("CroppedBitmap.Source is null.");
            var r = SourceRect.IsEmpty
                ? new Int32Rect(0, 0, Source.PixelWidth, Source.PixelHeight)
                : SourceRect;
            int w = Math.Max(0, Math.Min(r.Width, Source.PixelWidth - r.X));
            int h = Math.Max(0, Math.Min(r.Height, Source.PixelHeight - r.Y));
            int stride = PixelConverter.CalcRowBytes(w, Source.Format.BitsPerPixel);
            var dst = new byte[stride * h];
            if (w > 0 && h > 0)
                Source.CopyPixels(new Int32Rect(r.X, r.Y, w, h), dst, stride, 0);
            InitializeBuffer(w, h, Source.DpiX, Source.DpiY, Source.Format, Source.Palette, dst, stride);
        }
    }

    public class TransformedBitmap : BitmapSource, ISupportInitialize
    {
        public BitmapSource Source { get; set; }
        public Transform Transform { get; set; }

        public TransformedBitmap() { }

        public TransformedBitmap(BitmapSource source, Transform transform)
        {
            Source = source;
            Transform = transform;
            Apply();
        }

        public void BeginInit() { }
        public void EndInit() => Apply();

        private void Apply()
        {
            if (Source == null)
                throw new InvalidOperationException("TransformedBitmap.Source is null.");

            BitmapSource cur = Source;
            if (Transform is TransformGroup group)
            {
                foreach (var t in group.Children)
                    cur = ApplySingle(cur, t);
            }
            else if (Transform != null)
            {
                cur = ApplySingle(cur, Transform);
            }

            InitializeBuffer(cur.PixelWidth, cur.PixelHeight, cur.DpiX, cur.DpiY,
                cur.Format, cur.Palette, cur.PixelBuffer, cur.PixelStride);
        }

        private static BitmapSource ApplySingle(BitmapSource src, Transform transform)
        {
            if (transform is ScaleTransform st)
            {
                bool flipX = st.ScaleX < 0;
                bool flipY = st.ScaleY < 0;
                double ax = Math.Abs(st.ScaleX);
                double ay = Math.Abs(st.ScaleY);

                // Fast lossless vertical flip preserving original pixel format & palette
                if (!flipX && flipY && Math.Abs(ax - 1.0) < 1e-6 && Math.Abs(ay - 1.0) < 1e-6)
                {
                    int h = src.PixelHeight;
                    int stride = src.PixelStride;
                    var dst = new byte[stride * h];
                    for (int y = 0; y < h; y++)
                        Buffer.BlockCopy(src.PixelBuffer, (h - 1 - y) * stride, dst, y * stride, stride);
                    return new BitmapSource(src.PixelWidth, h, src.DpiX, src.DpiY, src.Format, src.Palette, dst, stride);
                }

                // General flip / nearest-bilinear scale via BGRA32
                var bgra = PixelConverter.ToBgra32(src);
                int sw = src.PixelWidth;
                int sh = src.PixelHeight;
                int dw = Math.Max(1, (int)Math.Round(sw * ax));
                int dh = Math.Max(1, (int)Math.Round(sh * ay));
                var dstBgra = new byte[dw * dh * 4];
                for (int y = 0; y < dh; y++)
                {
                    int sy = (int)((y * (long)sh) / dh);
                    if (flipY) sy = sh - 1 - sy;
                    sy = Math.Clamp(sy, 0, sh - 1);
                    for (int x = 0; x < dw; x++)
                    {
                        int sx = (int)((x * (long)sw) / dw);
                        if (flipX) sx = sw - 1 - sx;
                        sx = Math.Clamp(sx, 0, sw - 1);
                        int si = (sy * sw + sx) * 4;
                        int di = (y * dw + x) * 4;
                        dstBgra[di] = bgra[si];
                        dstBgra[di + 1] = bgra[si + 1];
                        dstBgra[di + 2] = bgra[si + 2];
                        dstBgra[di + 3] = bgra[si + 3];
                    }
                }
                var outBmp = new BitmapSource(dw, dh, src.DpiX, src.DpiY, PixelFormats.Bgra32, null, dstBgra, dw * 4);
                if (!src.Format.IsIndexed && src.Format != PixelFormats.Bgra32 && Math.Abs(ax - 1.0) < 1e-6 && Math.Abs(ay - 1.0) < 1e-6)
                    return new FormatConvertedBitmap(outBmp, src.Format, src.Palette, 0);
                return outBmp;
            }

            if (transform is RotateTransform rt)
            {
                int deg = ((int)Math.Round(rt.Angle) % 360 + 360) % 360;
                if (deg == 0) return src;
                var bgra = PixelConverter.ToBgra32(src);
                int sw = src.PixelWidth, sh = src.PixelHeight;
                int dw = (deg == 90 || deg == 270) ? sh : sw;
                int dh = (deg == 90 || deg == 270) ? sw : sh;
                var dst = new byte[dw * dh * 4];
                for (int y = 0; y < sh; y++)
                {
                    for (int x = 0; x < sw; x++)
                    {
                        int dx, dy;
                        if (deg == 90) { dx = sh - 1 - y; dy = x; }
                        else if (deg == 180) { dx = sw - 1 - x; dy = sh - 1 - y; }
                        else if (deg == 270) { dx = y; dy = sw - 1 - x; }
                        else { dx = x; dy = y; }
                        int si = (y * sw + x) * 4;
                        int di = (dy * dw + dx) * 4;
                        dst[di] = bgra[si];
                        dst[di + 1] = bgra[si + 1];
                        dst[di + 2] = bgra[si + 2];
                        dst[di + 3] = bgra[si + 3];
                    }
                }
                return new BitmapSource(dw, dh, src.DpiX, src.DpiY, PixelFormats.Bgra32, null, dst, dw * 4);
            }

            return src;
        }
    }

    public sealed class DrawingContext : IDisposable
    {
        internal readonly List<(BitmapSource Image, Rect Rect)> Operations;

        internal DrawingContext(List<(BitmapSource, Rect)> operations)
        {
            Operations = operations;
        }

        public void DrawImage(ImageSource imageSource, Rect rectangle)
        {
            if (imageSource is BitmapSource bs)
                Operations.Add((bs, rectangle));
        }

        public void Close() { }
        public void Dispose() { }
    }

    public class DrawingVisual : Visual
    {
        internal readonly List<(BitmapSource Image, Rect Rect)> Operations = new List<(BitmapSource, Rect)>();

        public DrawingContext RenderOpen()
        {
            Operations.Clear();
            return new DrawingContext(Operations);
        }
    }

    public class RenderTargetBitmap : BitmapSource
    {
        public RenderTargetBitmap(int pixelWidth, int pixelHeight, double dpiX, double dpiY, PixelFormat pixelFormat)
        {
            if (pixelFormat == PixelFormats.Default)
                pixelFormat = PixelFormats.Pbgra32;
            int stride = pixelWidth * 4;
            InitializeBuffer(pixelWidth, pixelHeight, dpiX, dpiY, pixelFormat, null, new byte[stride * pixelHeight], stride);
        }

        public void Render(Visual visual)
        {
            if (visual is not DrawingVisual dv)
                return;

            // Compose in premultiplied BGRA (Pbgra32) using Porter-Duff SrcOver
            bool isPremul = Format == PixelFormats.Pbgra32;
            int cw = PixelWidth, ch = PixelHeight;
            var canvas = PixelBuffer;

            foreach (var (img, rect) in dv.Operations)
            {
                if (img == null || img.PixelWidth <= 0 || img.PixelHeight <= 0)
                    continue;
                int dstX = (int)Math.Round(rect.X);
                int dstY = (int)Math.Round(rect.Y);
                int dstW = (int)Math.Round(rect.Width);
                int dstH = (int)Math.Round(rect.Height);
                if (dstW <= 0 || dstH <= 0)
                    continue;

                var srcBgra = PixelConverter.ToBgra32(img);
                int sw = img.PixelWidth, sh = img.PixelHeight;

                for (int y = 0; y < dstH; y++)
                {
                    int cy = dstY + y;
                    if (cy < 0 || cy >= ch) continue;
                    int sy = (int)((long)y * sh / dstH);
                    for (int x = 0; x < dstW; x++)
                    {
                        int cx = dstX + x;
                        if (cx < 0 || cx >= cw) continue;
                        int sx = (int)((long)x * sw / dstW);
                        int si = (sy * sw + sx) * 4;
                        int di = (cy * cw + cx) * 4;

                        int sa = srcBgra[si + 3];
                        if (sa == 0) continue;

                        int sb = (srcBgra[si] * sa + 127) / 255;
                        int sg = (srcBgra[si + 1] * sa + 127) / 255;
                        int sr = (srcBgra[si + 2] * sa + 127) / 255;

                        if (sa == 255)
                        {
                            canvas[di] = srcBgra[si];
                            canvas[di + 1] = srcBgra[si + 1];
                            canvas[di + 2] = srcBgra[si + 2];
                            canvas[di + 3] = 255;
                            continue;
                        }

                        int invA = 255 - sa;
                        int da = canvas[di + 3];
                        int db = isPremul ? canvas[di] : (canvas[di] * da + 127) / 255;
                        int dg = isPremul ? canvas[di + 1] : (canvas[di + 1] * da + 127) / 255;
                        int dr = isPremul ? canvas[di + 2] : (canvas[di + 2] * da + 127) / 255;

                        int oa = sa + (da * invA + 127) / 255;
                        int ob = sb + (db * invA + 127) / 255;
                        int og = sg + (dg * invA + 127) / 255;
                        int or_ = sr + (dr * invA + 127) / 255;

                        if (isPremul || oa == 0)
                        {
                            canvas[di] = (byte)Math.Min(255, ob);
                            canvas[di + 1] = (byte)Math.Min(255, og);
                            canvas[di + 2] = (byte)Math.Min(255, or_);
                            canvas[di + 3] = (byte)Math.Min(255, oa);
                        }
                        else
                        {
                            canvas[di] = (byte)Math.Min(255, (ob * 255 + oa / 2) / oa);
                            canvas[di + 1] = (byte)Math.Min(255, (og * 255 + oa / 2) / oa);
                            canvas[di + 2] = (byte)Math.Min(255, (or_ * 255 + oa / 2) / oa);
                            canvas[di + 3] = (byte)Math.Min(255, oa);
                        }
                    }
                }
            }
        }
    }
}
