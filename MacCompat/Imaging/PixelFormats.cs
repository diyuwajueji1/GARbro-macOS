// GARbro-macOS - Minimal cross-platform WPF imaging primitives shim
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace System.IO
{
    public class FileFormatException : FormatException
    {
        public Uri SourceUri { get; }
        public FileFormatException() { }
        public FileFormatException(string message) : base(message) { }
        public FileFormatException(string message, Exception innerException) : base(message, innerException) { }
        public FileFormatException(Uri sourceUri) => SourceUri = sourceUri;
        public FileFormatException(Uri sourceUri, string message) : base(message) => SourceUri = sourceUri;
        public FileFormatException(Uri sourceUri, Exception innerException) : base(null, innerException) => SourceUri = sourceUri;
        public FileFormatException(Uri sourceUri, string message, Exception innerException) : base(message, innerException) => SourceUri = sourceUri;
    }
}

namespace System.Windows
{
    public struct Int32Rect : IEquatable<Int32Rect>
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }

        public static Int32Rect Empty => new Int32Rect(0, 0, 0, 0);

        public bool IsEmpty => X == 0 && Y == 0 && Width == 0 && Height == 0;
        public bool HasArea => Width > 0 && Height > 0;

        public Int32Rect(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public bool Equals(Int32Rect other) =>
            X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;

        public override bool Equals(object obj) => obj is Int32Rect r && Equals(r);
        public override int GetHashCode() => HashCode.Combine(X, Y, Width, Height);
        public static bool operator ==(Int32Rect a, Int32Rect b) => a.Equals(b);
        public static bool operator !=(Int32Rect a, Int32Rect b) => !a.Equals(b);
    }

    public struct Rect : IEquatable<Rect>
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }

        public double Left => X;
        public double Top => Y;
        public double Right => X + Width;
        public double Bottom => Y + Height;
        public bool IsEmpty => Width < 0 || Height < 0;

        public static Rect Empty => new Rect { X = double.PositiveInfinity, Y = double.PositiveInfinity, Width = double.NegativeInfinity, Height = double.NegativeInfinity };

        public Rect(double x, double y, double width, double height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public Rect(Point location, Size size)
        {
            X = location.X;
            Y = location.Y;
            Width = size.Width;
            Height = size.Height;
        }

        public bool Equals(Rect other) =>
            X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;

        public override bool Equals(object obj) => obj is Rect r && Equals(r);
        public override int GetHashCode() => HashCode.Combine(X, Y, Width, Height);
        public static bool operator ==(Rect a, Rect b) => a.Equals(b);
        public static bool operator !=(Rect a, Rect b) => !a.Equals(b);
    }

    public struct Point
    {
        public double X { get; set; }
        public double Y { get; set; }

        public Point(double x, double y)
        {
            X = x;
            Y = y;
        }
    }

    public struct Size
    {
        public double Width { get; set; }
        public double Height { get; set; }

        public Size(double width, double height)
        {
            Width = width;
            Height = height;
        }
    }

    public class DependencyObject { }

    public class Freezable : DependencyObject
    {
        public bool IsFrozen { get; private set; }
        public bool CanFreeze => true;
        public void Freeze() => IsFrozen = true;
    }

    public class RoutedEventArgs : EventArgs
    {
        public object Source { get; set; }
        public bool Handled { get; set; }
    }

    public delegate void RoutedEventHandler(object sender, RoutedEventArgs e);
}

namespace System.Windows.Media
{
    public struct Color : IEquatable<Color>
    {
        public byte A { get; set; }
        public byte R { get; set; }
        public byte G { get; set; }
        public byte B { get; set; }

        public static Color FromArgb(byte a, byte r, byte g, byte b) =>
            new Color { A = a, R = r, G = g, B = b };

        public static Color FromRgb(byte r, byte g, byte b) =>
            new Color { A = 255, R = r, G = g, B = b };

        public static Color Add(Color a, Color b) =>
            FromArgb((byte)Math.Min(255, a.A + b.A), (byte)Math.Min(255, a.R + b.R),
                     (byte)Math.Min(255, a.G + b.G), (byte)Math.Min(255, a.B + b.B));

        public static Color Subtract(Color a, Color b) =>
            FromArgb((byte)Math.Max(0, a.A - b.A), (byte)Math.Max(0, a.R - b.R),
                     (byte)Math.Max(0, a.G - b.G), (byte)Math.Max(0, a.B - b.B));

        public static Color operator +(Color a, Color b) => Add(a, b);
        public static Color operator -(Color a, Color b) => Subtract(a, b);

        public bool Equals(Color other) => A == other.A && R == other.R && G == other.G && B == other.B;
        public override bool Equals(object obj) => obj is Color c && Equals(c);
        public override int GetHashCode() => HashCode.Combine(A, R, G, B);
        public static bool operator ==(Color a, Color b) => a.Equals(b);
        public static bool operator !=(Color a, Color b) => !a.Equals(b);
        public override string ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
    }

    public static class Colors
    {
        public static Color Transparent => Color.FromArgb(0, 255, 255, 255);
        public static Color Black => Color.FromRgb(0, 0, 0);
        public static Color White => Color.FromRgb(255, 255, 255);
        public static Color Red => Color.FromRgb(255, 0, 0);
        public static Color Green => Color.FromRgb(0, 128, 0);
        public static Color Blue => Color.FromRgb(0, 0, 255);
    }

    public enum PixelFormatId
    {
        Default = 0,
        Indexed1,
        Indexed2,
        Indexed4,
        Indexed8,
        BlackWhite,
        Gray2,
        Gray4,
        Gray8,
        Gray16,
        Bgr555,
        Bgr565,
        Bgr24,
        Rgb24,
        Bgr32,
        Bgra32,
        Pbgra32,
        Rgb48,
        Rgba64,
        Prgba64,
        Cmyk32,
        Bgr101010,
    }

    public struct PixelFormat : IEquatable<PixelFormat>
    {
        internal PixelFormatId Id { get; }
        public int BitsPerPixel { get; }
        public string Name { get; }

        internal PixelFormat(PixelFormatId id, int bpp, string name)
        {
            Id = id;
            BitsPerPixel = bpp;
            Name = name;
        }

        public bool IsIndexed =>
            Id == PixelFormatId.Indexed1 || Id == PixelFormatId.Indexed2 ||
            Id == PixelFormatId.Indexed4 || Id == PixelFormatId.Indexed8;

        public bool HasAlpha =>
            Id == PixelFormatId.Bgra32 || Id == PixelFormatId.Pbgra32 ||
            Id == PixelFormatId.Rgba64 || Id == PixelFormatId.Prgba64;

        public bool Equals(PixelFormat other) => Id == other.Id;
        public override bool Equals(object obj) => obj is PixelFormat pf && Equals(pf);
        public override int GetHashCode() => (int)Id;
        public static bool operator ==(PixelFormat a, PixelFormat b) => a.Id == b.Id;
        public static bool operator !=(PixelFormat a, PixelFormat b) => a.Id != b.Id;
        public override string ToString() => Name ?? Id.ToString();
    }

    public static class PixelFormats
    {
        public static PixelFormat Default { get; } = new PixelFormat(PixelFormatId.Default, 0, "Default");
        public static PixelFormat Indexed1 { get; } = new PixelFormat(PixelFormatId.Indexed1, 1, "Indexed1");
        public static PixelFormat Indexed2 { get; } = new PixelFormat(PixelFormatId.Indexed2, 2, "Indexed2");
        public static PixelFormat Indexed4 { get; } = new PixelFormat(PixelFormatId.Indexed4, 4, "Indexed4");
        public static PixelFormat Indexed8 { get; } = new PixelFormat(PixelFormatId.Indexed8, 8, "Indexed8");
        public static PixelFormat BlackWhite { get; } = new PixelFormat(PixelFormatId.BlackWhite, 1, "BlackWhite");
        public static PixelFormat Gray2 { get; } = new PixelFormat(PixelFormatId.Gray2, 2, "Gray2");
        public static PixelFormat Gray4 { get; } = new PixelFormat(PixelFormatId.Gray4, 4, "Gray4");
        public static PixelFormat Gray8 { get; } = new PixelFormat(PixelFormatId.Gray8, 8, "Gray8");
        public static PixelFormat Gray16 { get; } = new PixelFormat(PixelFormatId.Gray16, 16, "Gray16");
        public static PixelFormat Bgr555 { get; } = new PixelFormat(PixelFormatId.Bgr555, 16, "Bgr555");
        public static PixelFormat Bgr565 { get; } = new PixelFormat(PixelFormatId.Bgr565, 16, "Bgr565");
        public static PixelFormat Bgr24 { get; } = new PixelFormat(PixelFormatId.Bgr24, 24, "Bgr24");
        public static PixelFormat Rgb24 { get; } = new PixelFormat(PixelFormatId.Rgb24, 24, "Rgb24");
        public static PixelFormat Bgr32 { get; } = new PixelFormat(PixelFormatId.Bgr32, 32, "Bgr32");
        public static PixelFormat Bgra32 { get; } = new PixelFormat(PixelFormatId.Bgra32, 32, "Bgra32");
        public static PixelFormat Pbgra32 { get; } = new PixelFormat(PixelFormatId.Pbgra32, 32, "Pbgra32");
        public static PixelFormat Rgb48 { get; } = new PixelFormat(PixelFormatId.Rgb48, 48, "Rgb48");
        public static PixelFormat Rgba64 { get; } = new PixelFormat(PixelFormatId.Rgba64, 64, "Rgba64");
        public static PixelFormat Prgba64 { get; } = new PixelFormat(PixelFormatId.Prgba64, 64, "Prgba64");
        public static PixelFormat Cmyk32 { get; } = new PixelFormat(PixelFormatId.Cmyk32, 32, "Cmyk32");
        public static PixelFormat Bgr101010 { get; } = new PixelFormat(PixelFormatId.Bgr101010, 32, "Bgr101010");
    }

    public abstract class Transform : System.Windows.Freezable { }

    public class ScaleTransform : Transform
    {
        public double ScaleX { get; set; } = 1.0;
        public double ScaleY { get; set; } = 1.0;
        public double CenterX { get; set; }
        public double CenterY { get; set; }

        public ScaleTransform() { }
        public ScaleTransform(double scaleX, double scaleY)
        {
            ScaleX = scaleX;
            ScaleY = scaleY;
        }
        public ScaleTransform(double scaleX, double scaleY, double centerX, double centerY)
        {
            ScaleX = scaleX;
            ScaleY = scaleY;
            CenterX = centerX;
            CenterY = centerY;
        }
    }

    public class RotateTransform : Transform
    {
        public double Angle { get; set; }
        public double CenterX { get; set; }
        public double CenterY { get; set; }

        public RotateTransform() { }
        public RotateTransform(double angle) => Angle = angle;
    }

    public class TransformGroup : Transform
    {
        public List<Transform> Children { get; } = new List<Transform>();
    }

    public abstract class ImageSource : System.Windows.Freezable
    {
        public abstract double Width { get; }
        public abstract double Height { get; }
    }

    public abstract class Visual : System.Windows.DependencyObject { }
}

namespace System.Windows.Media.Imaging
{
    [Flags]
    public enum BitmapCreateOptions
    {
        None = 0,
        PreservePixelFormat = 1,
        DelayCreation = 2,
        IgnoreColorProfile = 4,
        IgnoreImageCache = 8,
    }

    public enum BitmapCacheOption
    {
        Default = 0,
        OnDemand = 0,
        OnLoad = 1,
        None = 2,
    }

    public enum TiffCompressOption
    {
        Default = 0,
        None = 1,
        Ccitt3 = 2,
        Ccitt4 = 3,
        Lzw = 4,
        Rle = 5,
        Zip = 6,
    }

    public class BitmapMetadata : System.Windows.Freezable
    {
        private readonly Dictionary<string, object> m_queries = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        public string Format { get; }

        public BitmapMetadata(string containerFormat)
        {
            Format = containerFormat ?? string.Empty;
        }

        public bool ContainsQuery(string query) => m_queries.ContainsKey(query);
        public object GetQuery(string query) => m_queries.TryGetValue(query, out var val) ? val : null;
        public void SetQuery(string query, object value) => m_queries[query] = value;
    }

    public class BitmapPalette
    {
        public IList<Color> Colors { get; }

        public BitmapPalette(IList<Color> colors)
        {
            if (colors == null)
                throw new ArgumentNullException(nameof(colors));
            Colors = new ReadOnlyCollection<Color>(colors.ToArray());
        }

        public BitmapPalette(BitmapSource bitmapSource, int maxColorCount)
        {
            if (bitmapSource?.Palette != null)
            {
                Colors = new ReadOnlyCollection<Color>(bitmapSource.Palette.Colors.Take(maxColorCount).ToArray());
                return;
            }
            // Quantize or extract unique colors up to maxColorCount
            var unique = new List<Color>(Math.Min(maxColorCount, 256));
            var seen = new HashSet<uint>();
            if (bitmapSource != null)
            {
                var bgra = PixelConverter.ToBgra32(bitmapSource);
                for (int i = 0; i + 3 < bgra.Length && unique.Count < maxColorCount; i += 4)
                {
                    uint key = (uint)(bgra[i] | (bgra[i + 1] << 8) | (bgra[i + 2] << 16) | (bgra[i + 3] << 24));
                    if (seen.Add(key))
                        unique.Add(Color.FromArgb(bgra[i + 3], bgra[i + 2], bgra[i + 1], bgra[i]));
                }
            }
            if (unique.Count == 0)
                unique.Add(Media.Colors.Black);
            Colors = new ReadOnlyCollection<Color>(unique);
        }
    }

    public static class BitmapPalettes
    {
        public static BitmapPalette BlackAndWhite { get; } = new BitmapPalette(new[]
        {
            Color.FromRgb(0, 0, 0),
            Color.FromRgb(255, 255, 255)
        });

        public static BitmapPalette Gray4 { get; } = BuildGrayPalette(4);
        public static BitmapPalette Gray16 { get; } = BuildGrayPalette(16);
        public static BitmapPalette Gray256 { get; } = BuildGrayPalette(256);

        public static BitmapPalette Halftone256 { get; } = BuildHalftone256();
        public static BitmapPalette WebPalette { get; } = BuildWebPalette();

        private static BitmapPalette BuildGrayPalette(int count)
        {
            var colors = new Color[count];
            for (int i = 0; i < count; i++)
            {
                byte v = (byte)((i * 255) / (count - 1));
                colors[i] = Color.FromRgb(v, v, v);
            }
            return new BitmapPalette(colors);
        }

        private static BitmapPalette BuildHalftone256()
        {
            var list = new List<Color>(256);
            int[] steps = { 0, 51, 102, 153, 204, 255 };
            foreach (int r in steps)
                foreach (int g in steps)
                    foreach (int b in steps)
                        list.Add(Color.FromRgb((byte)r, (byte)g, (byte)b));
            while (list.Count < 256)
            {
                byte v = (byte)((list.Count - 216) * 255 / 39);
                list.Add(Color.FromRgb(v, v, v));
            }
            return new BitmapPalette(list);
        }

        private static BitmapPalette BuildWebPalette() => Halftone256;
    }

    internal static class PixelConverter
    {
        public static int CalcRowBytes(int width, int bpp)
        {
            if (width <= 0 || bpp <= 0) return 0;
            return (int)(((long)width * bpp + 7) / 8);
        }

        /// <summary>
        /// Convert any BitmapSource into tightly packed straight Bgra32 (width * 4 stride).
        /// Preserves exact straight-alpha RGB values even when alpha == 0.
        /// </summary>
        public static byte[] ToBgra32(BitmapSource src)
        {
            int w = src.PixelWidth;
            int h = src.PixelHeight;
            var dst = new byte[w * h * 4];
            if (w == 0 || h == 0)
                return dst;

            var s = src.PixelBuffer;
            int sStride = src.PixelStride;
            int dStride = w * 4;
            var pal = src.Palette?.Colors;

            switch (src.Format.Id)
            {
                case PixelFormatId.Bgra32:
                    for (int y = 0; y < h; y++)
                        Buffer.BlockCopy(s, y * sStride, dst, y * dStride, dStride);
                    break;

                case PixelFormatId.Bgr32:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            dst[di] = s[si];
                            dst[di + 1] = s[si + 1];
                            dst[di + 2] = s[si + 2];
                            dst[di + 3] = 255;
                            si += 4;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Pbgra32:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            byte a = s[si + 3];
                            if (a == 0)
                            {
                                dst[di] = 0;
                                dst[di + 1] = 0;
                                dst[di + 2] = 0;
                                dst[di + 3] = 0;
                            }
                            else if (a == 255)
                            {
                                dst[di] = s[si];
                                dst[di + 1] = s[si + 1];
                                dst[di + 2] = s[si + 2];
                                dst[di + 3] = 255;
                            }
                            else
                            {
                                dst[di] = (byte)Math.Min(255, (s[si] * 255 + a / 2) / a);
                                dst[di + 1] = (byte)Math.Min(255, (s[si + 1] * 255 + a / 2) / a);
                                dst[di + 2] = (byte)Math.Min(255, (s[si + 2] * 255 + a / 2) / a);
                                dst[di + 3] = a;
                            }
                            si += 4;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Bgr24:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            dst[di] = s[si];
                            dst[di + 1] = s[si + 1];
                            dst[di + 2] = s[si + 2];
                            dst[di + 3] = 255;
                            si += 3;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Rgb24:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            dst[di] = s[si + 2];
                            dst[di + 1] = s[si + 1];
                            dst[di + 2] = s[si];
                            dst[di + 3] = 255;
                            si += 3;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Bgr555:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            ushort px = (ushort)(s[si] | (s[si + 1] << 8));
                            int b5 = px & 0x1F;
                            int g5 = (px >> 5) & 0x1F;
                            int r5 = (px >> 10) & 0x1F;
                            dst[di] = (byte)((b5 << 3) | (b5 >> 2));
                            dst[di + 1] = (byte)((g5 << 3) | (g5 >> 2));
                            dst[di + 2] = (byte)((r5 << 3) | (r5 >> 2));
                            dst[di + 3] = 255;
                            si += 2;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Bgr565:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            ushort px = (ushort)(s[si] | (s[si + 1] << 8));
                            int b5 = px & 0x1F;
                            int g6 = (px >> 5) & 0x3F;
                            int r5 = (px >> 11) & 0x1F;
                            dst[di] = (byte)((b5 << 3) | (b5 >> 2));
                            dst[di + 1] = (byte)((g6 << 2) | (g6 >> 4));
                            dst[di + 2] = (byte)((r5 << 3) | (r5 >> 2));
                            dst[di + 3] = 255;
                            si += 2;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Gray8:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            byte v = s[si + x];
                            dst[di] = v;
                            dst[di + 1] = v;
                            dst[di + 2] = v;
                            dst[di + 3] = 255;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Gray16:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            byte v = s[si + 1]; // little-endian 16-bit high byte
                            dst[di] = v;
                            dst[di + 1] = v;
                            dst[di + 2] = v;
                            dst[di + 3] = 255;
                            si += 2;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Gray4:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            int nibble = (x & 1) == 0 ? (s[si + (x >> 1)] >> 4) : (s[si + (x >> 1)] & 0x0F);
                            byte v = (byte)(nibble * 17);
                            dst[di] = v;
                            dst[di + 1] = v;
                            dst[di + 2] = v;
                            dst[di + 3] = 255;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Gray2:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            int shift = 6 - ((x & 3) * 2);
                            int bits = (s[si + (x >> 2)] >> shift) & 3;
                            byte v = (byte)(bits * 85);
                            dst[di] = v;
                            dst[di + 1] = v;
                            dst[di + 2] = v;
                            dst[di + 3] = 255;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.BlackWhite:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            int bit = (s[si + (x >> 3)] >> (7 - (x & 7))) & 1;
                            byte v = bit != 0 ? (byte)255 : (byte)0;
                            dst[di] = v;
                            dst[di + 1] = v;
                            dst[di + 2] = v;
                            dst[di + 3] = 255;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Indexed8:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            int idx = s[si + x];
                            Color c = (pal != null && idx < pal.Count) ? pal[idx] : Color.FromRgb((byte)idx, (byte)idx, (byte)idx);
                            dst[di] = c.B;
                            dst[di + 1] = c.G;
                            dst[di + 2] = c.R;
                            dst[di + 3] = c.A;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Indexed4:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            int idx = (x & 1) == 0 ? (s[si + (x >> 1)] >> 4) : (s[si + (x >> 1)] & 0x0F);
                            Color c = (pal != null && idx < pal.Count) ? pal[idx] : Color.FromRgb((byte)(idx * 17), (byte)(idx * 17), (byte)(idx * 17));
                            dst[di] = c.B;
                            dst[di + 1] = c.G;
                            dst[di + 2] = c.R;
                            dst[di + 3] = c.A;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Indexed2:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            int shift = 6 - ((x & 3) * 2);
                            int idx = (s[si + (x >> 2)] >> shift) & 3;
                            Color c = (pal != null && idx < pal.Count) ? pal[idx] : Color.FromRgb((byte)(idx * 85), (byte)(idx * 85), (byte)(idx * 85));
                            dst[di] = c.B;
                            dst[di + 1] = c.G;
                            dst[di + 2] = c.R;
                            dst[di + 3] = c.A;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Indexed1:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            int idx = (s[si + (x >> 3)] >> (7 - (x & 7))) & 1;
                            Color c = (pal != null && idx < pal.Count) ? pal[idx] : (idx != 0 ? Colors.White : Colors.Black);
                            dst[di] = c.B;
                            dst[di + 1] = c.G;
                            dst[di + 2] = c.R;
                            dst[di + 3] = c.A;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Rgba64:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            dst[di + 2] = s[si + 1]; // R
                            dst[di + 1] = s[si + 3]; // G
                            dst[di] = s[si + 5];     // B
                            dst[di + 3] = s[si + 7]; // A
                            si += 8;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Prgba64:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            byte a = s[si + 7];
                            if (a == 0)
                            {
                                dst[di] = dst[di + 1] = dst[di + 2] = dst[di + 3] = 0;
                            }
                            else
                            {
                                dst[di + 2] = (byte)Math.Min(255, (s[si + 1] * 255 + a / 2) / a);
                                dst[di + 1] = (byte)Math.Min(255, (s[si + 3] * 255 + a / 2) / a);
                                dst[di] = (byte)Math.Min(255, (s[si + 5] * 255 + a / 2) / a);
                                dst[di + 3] = a;
                            }
                            si += 8;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Rgb48:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            dst[di + 2] = s[si + 1];
                            dst[di + 1] = s[si + 3];
                            dst[di] = s[si + 5];
                            dst[di + 3] = 255;
                            si += 6;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Cmyk32:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            int c = s[si], m = s[si + 1], yl = s[si + 2], k = s[si + 3];
                            int ik = 255 - k;
                            dst[di + 2] = (byte)(((255 - c) * ik) / 255);
                            dst[di + 1] = (byte)(((255 - m) * ik) / 255);
                            dst[di] = (byte)(((255 - yl) * ik) / 255);
                            dst[di + 3] = 255;
                            si += 4;
                            di += 4;
                        }
                    }
                    break;

                case PixelFormatId.Bgr101010:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * dStride;
                        for (int x = 0; x < w; x++)
                        {
                            uint px = (uint)(s[si] | (s[si + 1] << 8) | (s[si + 2] << 16) | (s[si + 3] << 24));
                            dst[di] = (byte)((px & 0x3FF) >> 2);
                            dst[di + 1] = (byte)(((px >> 10) & 0x3FF) >> 2);
                            dst[di + 2] = (byte)(((px >> 20) & 0x3FF) >> 2);
                            dst[di + 3] = 255;
                            si += 4;
                            di += 4;
                        }
                    }
                    break;

                default:
                    throw new NotSupportedException($"Unsupported source pixel format: {src.Format}");
            }

            return dst;
        }

        public static (byte[] pixels, int stride, BitmapPalette palette) Convert(
            BitmapSource src, PixelFormat dstFormat, BitmapPalette dstPalette)
        {
            if (src.Format == dstFormat && (dstPalette == null || !dstFormat.IsIndexed))
            {
                int copyStride = CalcRowBytes(src.PixelWidth, dstFormat.BitsPerPixel);
                var copy = new byte[copyStride * src.PixelHeight];
                for (int y = 0; y < src.PixelHeight; y++)
                    Buffer.BlockCopy(src.PixelBuffer, y * src.PixelStride, copy, y * copyStride, copyStride);
                return (copy, copyStride, src.Palette);
            }

            int w = src.PixelWidth;
            int h = src.PixelHeight;
            var bgra = ToBgra32(src);

            if (dstFormat == PixelFormats.Bgra32)
                return (bgra, w * 4, null);

            int stride = CalcRowBytes(w, dstFormat.BitsPerPixel);
            var dst = new byte[stride * h];
            int sStride = w * 4;

            switch (dstFormat.Id)
            {
                case PixelFormatId.Bgr32:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            dst[di] = bgra[si];
                            dst[di + 1] = bgra[si + 1];
                            dst[di + 2] = bgra[si + 2];
                            dst[di + 3] = 255;
                            si += 4;
                            di += 4;
                        }
                    }
                    return (dst, stride, null);

                case PixelFormatId.Pbgra32:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            int a = bgra[si + 3];
                            dst[di] = (byte)((bgra[si] * a + 127) / 255);
                            dst[di + 1] = (byte)((bgra[si + 1] * a + 127) / 255);
                            dst[di + 2] = (byte)((bgra[si + 2] * a + 127) / 255);
                            dst[di + 3] = (byte)a;
                            si += 4;
                            di += 4;
                        }
                    }
                    return (dst, stride, null);

                case PixelFormatId.Bgr24:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            dst[di] = bgra[si];
                            dst[di + 1] = bgra[si + 1];
                            dst[di + 2] = bgra[si + 2];
                            si += 4;
                            di += 3;
                        }
                    }
                    return (dst, stride, null);

                case PixelFormatId.Rgb24:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            dst[di] = bgra[si + 2];
                            dst[di + 1] = bgra[si + 1];
                            dst[di + 2] = bgra[si];
                            si += 4;
                            di += 3;
                        }
                    }
                    return (dst, stride, null);

                case PixelFormatId.Bgr555:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            int px = (bgra[si] >> 3) | ((bgra[si + 1] >> 3) << 5) | ((bgra[si + 2] >> 3) << 10);
                            dst[di] = (byte)px;
                            dst[di + 1] = (byte)(px >> 8);
                            si += 4;
                            di += 2;
                        }
                    }
                    return (dst, stride, null);

                case PixelFormatId.Bgr565:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            int px = (bgra[si] >> 3) | ((bgra[si + 1] >> 2) << 5) | ((bgra[si + 2] >> 3) << 11);
                            dst[di] = (byte)px;
                            dst[di + 1] = (byte)(px >> 8);
                            si += 4;
                            di += 2;
                        }
                    }
                    return (dst, stride, null);

                case PixelFormatId.Gray8:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            dst[di + x] = (byte)((bgra[si + 2] * 299 + bgra[si + 1] * 587 + bgra[si] * 114 + 500) / 1000);
                            si += 4;
                        }
                    }
                    return (dst, stride, null);

                case PixelFormatId.Gray4:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            int g = (bgra[si + 2] * 299 + bgra[si + 1] * 587 + bgra[si] * 114 + 500) / 1000;
                            int n = g >> 4;
                            if ((x & 1) == 0) dst[di + (x >> 1)] = (byte)(n << 4);
                            else dst[di + (x >> 1)] |= (byte)n;
                            si += 4;
                        }
                    }
                    return (dst, stride, null);

                case PixelFormatId.Gray16:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            byte g = (byte)((bgra[si + 2] * 299 + bgra[si + 1] * 587 + bgra[si] * 114 + 500) / 1000);
                            dst[di] = g;
                            dst[di + 1] = g;
                            si += 4;
                            di += 2;
                        }
                    }
                    return (dst, stride, null);

                case PixelFormatId.BlackWhite:
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            int g = (bgra[si + 2] * 299 + bgra[si + 1] * 587 + bgra[si] * 114 + 500) / 1000;
                            if (g >= 128)
                                dst[di + (x >> 3)] |= (byte)(1 << (7 - (x & 7)));
                            si += 4;
                        }
                    }
                    return (dst, stride, null);

                case PixelFormatId.Indexed8:
                case PixelFormatId.Indexed4:
                case PixelFormatId.Indexed2:
                case PixelFormatId.Indexed1:
                {
                    int maxColors = 1 << dstFormat.BitsPerPixel;
                    var pal = dstPalette ?? src.Palette ?? new BitmapPalette(src, maxColors);
                    var colors = pal.Colors;
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * sStride;
                        int di = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            byte b = bgra[si], g = bgra[si + 1], r = bgra[si + 2];
                            int best = 0;
                            int bestDist = int.MaxValue;
                            int limit = Math.Min(colors.Count, maxColors);
                            for (int i = 0; i < limit; i++)
                            {
                                var c = colors[i];
                                int dr = r - c.R, dg = g - c.G, db = b - c.B;
                                int dist = dr * dr + dg * dg + db * db;
                                if (dist < bestDist)
                                {
                                    bestDist = dist;
                                    best = i;
                                    if (dist == 0) break;
                                }
                            }
                            if (dstFormat.Id == PixelFormatId.Indexed8)
                                dst[di + x] = (byte)best;
                            else if (dstFormat.Id == PixelFormatId.Indexed4)
                            {
                                if ((x & 1) == 0) dst[di + (x >> 1)] = (byte)(best << 4);
                                else dst[di + (x >> 1)] |= (byte)(best & 0x0F);
                            }
                            else if (dstFormat.Id == PixelFormatId.Indexed2)
                            {
                                int shift = 6 - ((x & 3) * 2);
                                dst[di + (x >> 2)] |= (byte)((best & 3) << shift);
                            }
                            else
                            {
                                if ((best & 1) != 0)
                                    dst[di + (x >> 3)] |= (byte)(1 << (7 - (x & 7)));
                            }
                            si += 4;
                        }
                    }
                    return (dst, stride, pal);
                }

                default:
                    throw new NotSupportedException($"Unsupported destination pixel format: {dstFormat}");
            }
        }
    }
}
