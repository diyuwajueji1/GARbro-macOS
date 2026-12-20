// GARbro-macOS - Native macOS ImageIO / CoreGraphics image codec bridge
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameRes.MacCompat.Imaging
{
    public static class ImageIOBridge
    {
        private const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        private const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
        private const string ImageIOLib = "/System/Library/Frameworks/ImageIO.framework/ImageIO";

        private const uint kCFStringEncodingUTF8 = 0x08000100;
        private const int kCFNumberFloat64Type = 6;
        private const int kCFNumberSInt32Type = 3;

        // CGImageAlphaInfo
        private const uint kCGImageAlphaNone = 0;
        private const uint kCGImageAlphaPremultipliedLast = 1;
        private const uint kCGImageAlphaPremultipliedFirst = 2;
        private const uint kCGImageAlphaLast = 3;
        private const uint kCGImageAlphaFirst = 4;
        private const uint kCGImageAlphaNoneSkipLast = 5;
        private const uint kCGImageAlphaNoneSkipFirst = 6;
        private const uint kCGImageAlphaOnly = 7;

        // CGBitmapInfo
        private const uint kCGBitmapAlphaInfoMask = 0x1F;
        private const uint kCGBitmapFloatComponents = 1u << 8;
        private const uint kCGBitmapByteOrderMask = 0x7000;
        private const uint kCGBitmapByteOrderDefault = 0u << 12;
        private const uint kCGBitmapByteOrder16Little = 1u << 12;
        private const uint kCGBitmapByteOrder32Little = 2u << 12;
        private const uint kCGBitmapByteOrder16Big = 3u << 12;
        private const uint kCGBitmapByteOrder32Big = 4u << 12;

        // CGColorSpaceModel
        private const int kCGColorSpaceModelMonochrome = 0;
        private const int kCGColorSpaceModelRGB = 1;

        // CoreFoundation
        [DllImport(CoreFoundationLib)] private static extern void CFRelease(IntPtr cf);
        [DllImport(CoreFoundationLib)] private static extern IntPtr CFDataCreate(IntPtr allocator, IntPtr bytes, nint length);
        [DllImport(CoreFoundationLib)] private static extern IntPtr CFDataCreateMutable(IntPtr allocator, nint capacity);
        [DllImport(CoreFoundationLib)] private static extern nint CFDataGetLength(IntPtr theData);
        [DllImport(CoreFoundationLib)] private static extern IntPtr CFDataGetBytePtr(IntPtr theData);
        [DllImport(CoreFoundationLib)] private static extern IntPtr CFStringCreateWithCString(IntPtr alloc, [MarshalAs(UnmanagedType.LPUTF8Str)] string cStr, uint encoding);
        [DllImport(CoreFoundationLib)] private static extern bool CFStringGetCString(IntPtr theString, byte[] buffer, nint bufferSize, uint encoding);
        [DllImport(CoreFoundationLib)] private static extern nint CFArrayGetCount(IntPtr theArray);
        [DllImport(CoreFoundationLib)] private static extern IntPtr CFArrayGetValueAtIndex(IntPtr theArray, nint idx);
        [DllImport(CoreFoundationLib)] private static extern IntPtr CFNumberCreate(IntPtr allocator, int theType, ref double valuePtr);
        [DllImport(CoreFoundationLib)] private static extern IntPtr CFNumberCreate(IntPtr allocator, int theType, ref int valuePtr);
        [DllImport(CoreFoundationLib)] private static extern IntPtr CFDictionaryCreateMutable(IntPtr allocator, nint capacity, IntPtr keyCallBacks, IntPtr valueCallBacks);
        [DllImport(CoreFoundationLib)] private static extern void CFDictionarySetValue(IntPtr theDict, IntPtr key, IntPtr value);

        // CoreGraphics
        [DllImport(CoreGraphicsLib)] private static extern IntPtr CGColorSpaceCreateDeviceRGB();
        [DllImport(CoreGraphicsLib)] private static extern IntPtr CGColorSpaceCreateDeviceGray();
        [DllImport(CoreGraphicsLib)] private static extern int CGColorSpaceGetModel(IntPtr space);
        [DllImport(CoreGraphicsLib)] private static extern void CGColorSpaceRelease(IntPtr space);
        [DllImport(CoreGraphicsLib)] private static extern IntPtr CGDataProviderCreateWithCFData(IntPtr data);
        [DllImport(CoreGraphicsLib)] private static extern void CGDataProviderRelease(IntPtr provider);
        [DllImport(CoreGraphicsLib)] private static extern IntPtr CGDataProviderCopyData(IntPtr provider);
        [DllImport(CoreGraphicsLib)] private static extern IntPtr CGImageGetDataProvider(IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern IntPtr CGImageGetColorSpace(IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern nuint CGImageGetWidth(IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern nuint CGImageGetHeight(IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern nuint CGImageGetBitsPerComponent(IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern nuint CGImageGetBitsPerPixel(IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern nuint CGImageGetBytesPerRow(IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern uint CGImageGetAlphaInfo(IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern uint CGImageGetBitmapInfo(IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern IntPtr CGImageCreate(
            nuint width, nuint height, nuint bitsPerComponent, nuint bitsPerPixel, nuint bytesPerRow,
            IntPtr space, uint bitmapInfo, IntPtr provider, IntPtr decode, bool shouldInterpolate, int intent);
        [DllImport(CoreGraphicsLib)] private static extern void CGImageRelease(IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern IntPtr CGBitmapContextCreate(
            IntPtr data, nuint width, nuint height, nuint bitsPerComponent, nuint bytesPerRow,
            IntPtr space, uint bitmapInfo);
        [DllImport(CoreGraphicsLib)] private static extern void CGContextDrawImage(IntPtr c, CGRect rect, IntPtr image);
        [DllImport(CoreGraphicsLib)] private static extern void CGContextRelease(IntPtr c);

        // ImageIO
        [DllImport(ImageIOLib)] private static extern IntPtr CGImageSourceCopyTypeIdentifiers();
        [DllImport(ImageIOLib)] private static extern IntPtr CGImageDestinationCopyTypeIdentifiers();
        [DllImport(ImageIOLib)] private static extern IntPtr CGImageSourceCreateWithData(IntPtr data, IntPtr options);
        [DllImport(ImageIOLib)] private static extern nuint CGImageSourceGetCount(IntPtr isrc);
        [DllImport(ImageIOLib)] private static extern IntPtr CGImageSourceCreateImageAtIndex(IntPtr isrc, nuint index, IntPtr options);
        [DllImport(ImageIOLib)] private static extern IntPtr CGImageDestinationCreateWithData(IntPtr data, IntPtr type, nuint count, IntPtr options);
        [DllImport(ImageIOLib)] private static extern void CGImageDestinationAddImage(IntPtr idst, IntPtr image, IntPtr properties);
        [DllImport(ImageIOLib)] private static extern bool CGImageDestinationFinalize(IntPtr idst);

        [StructLayout(LayoutKind.Sequential)]
        private struct CGRect
        {
            public double X, Y, Width, Height;
        }

        private static readonly Lazy<IntPtr> s_CfLib = new Lazy<IntPtr>(() => NativeLibrary.Load(CoreFoundationLib));
        private static readonly Lazy<IntPtr> s_ImgIoLib = new Lazy<IntPtr>(() => NativeLibrary.Load(ImageIOLib));
        private static IntPtr GetCfSymbol(string name) => NativeLibrary.GetExport(s_CfLib.Value, name);
        private static IntPtr GetImageIoConstString(string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(s_ImgIoLib.Value, name));

        private static readonly Lazy<HashSet<string>> s_ReadTypes = new Lazy<HashSet<string>>(() => ReadCFStringArray(CGImageSourceCopyTypeIdentifiers()));
        private static readonly Lazy<HashSet<string>> s_WriteTypes = new Lazy<HashSet<string>>(() => ReadCFStringArray(CGImageDestinationCopyTypeIdentifiers()));

        public static IReadOnlyCollection<string> SupportedReadTypes => s_ReadTypes.Value;
        public static IReadOnlyCollection<string> SupportedWriteTypes => s_WriteTypes.Value;
        public static bool CanReadType(string uti) => s_ReadTypes.Value.Contains(uti);
        public static bool CanWriteType(string uti) => s_WriteTypes.Value.Contains(uti);

        private static HashSet<string> ReadCFStringArray(IntPtr cfArray)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (cfArray == IntPtr.Zero) return result;
            try
            {
                nint count = CFArrayGetCount(cfArray);
                var buf = new byte[256];
                for (nint i = 0; i < count; i++)
                {
                    IntPtr item = CFArrayGetValueAtIndex(cfArray, i);
                    if (item != IntPtr.Zero && CFStringGetCString(item, buf, buf.Length, kCFStringEncodingUTF8))
                    {
                        int len = Array.IndexOf(buf, (byte)0);
                        if (len > 0)
                            result.Add(System.Text.Encoding.UTF8.GetString(buf, 0, len));
                    }
                }
            }
            finally
            {
                CFRelease(cfArray);
            }
            return result;
        }

        public static List<BitmapFrame> DecodeFrames(Stream stream, BitmapCreateOptions createOptions)
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            byte[] bytes = ms.ToArray();
            if (bytes.Length == 0)
                throw new InvalidDataException("Empty image stream.");

            GCHandle pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            IntPtr cfData = IntPtr.Zero;
            IntPtr imgSrc = IntPtr.Zero;
            try
            {
                cfData = CFDataCreate(IntPtr.Zero, pin.AddrOfPinnedObject(), bytes.Length);
                if (cfData == IntPtr.Zero)
                    throw new InvalidOperationException("CFDataCreate failed.");

                imgSrc = CGImageSourceCreateWithData(cfData, IntPtr.Zero);
                if (imgSrc == IntPtr.Zero)
                    throw new InvalidDataException("ImageIO could not recognize image format.");

                nuint count = CGImageSourceGetCount(imgSrc);
                if (count == 0)
                    throw new InvalidDataException("Image contains no frames.");

                var frames = new List<BitmapFrame>((int)count);
                for (nuint i = 0; i < count; i++)
                {
                    IntPtr cgImg = CGImageSourceCreateImageAtIndex(imgSrc, i, IntPtr.Zero);
                    if (cgImg == IntPtr.Zero)
                        continue;
                    try
                    {
                        var bmp = CGImageToBitmapSource(cgImg);
                        frames.Add(BitmapFrame.Create(bmp));
                    }
                    finally
                    {
                        CGImageRelease(cgImg);
                    }
                }
                if (frames.Count == 0)
                    throw new InvalidDataException("ImageIO failed to decode any frame.");
                return frames;
            }
            finally
            {
                if (imgSrc != IntPtr.Zero) CFRelease(imgSrc);
                if (cfData != IntPtr.Zero) CFRelease(cfData);
                pin.Free();
            }
        }

        private static BitmapSource CGImageToBitmapSource(IntPtr cgImg)
        {
            int w = (int)CGImageGetWidth(cgImg);
            int h = (int)CGImageGetHeight(cgImg);
            int bpc = (int)CGImageGetBitsPerComponent(cgImg);
            int bpp = (int)CGImageGetBitsPerPixel(cgImg);
            int bytesPerRow = (int)CGImageGetBytesPerRow(cgImg);
            uint alphaInfo = CGImageGetAlphaInfo(cgImg);
            uint bitmapInfo = CGImageGetBitmapInfo(cgImg);
            uint byteOrder = bitmapInfo & kCGBitmapByteOrderMask;
            bool isFloat = (bitmapInfo & kCGBitmapFloatComponents) != 0;
            IntPtr cs = CGImageGetColorSpace(cgImg);
            int csModel = cs != IntPtr.Zero ? CGColorSpaceGetModel(cs) : -1;

            // Direct raw pixel extraction path to avoid unintended color-profile shifts or alpha premultiplication loss
            if (!isFloat && bpc == 8)
            {
                IntPtr provider = CGImageGetDataProvider(cgImg);
                IntPtr rawData = provider != IntPtr.Zero ? CGDataProviderCopyData(provider) : IntPtr.Zero;
                if (rawData != IntPtr.Zero)
                {
                    try
                    {
                        nint rawLen = CFDataGetLength(rawData);
                        IntPtr rawPtr = CFDataGetBytePtr(rawData);
                        if (rawPtr != IntPtr.Zero && rawLen >= (nint)bytesPerRow * h)
                        {
                            // 8-bit Grayscale (no alpha)
                            if (csModel == kCGColorSpaceModelMonochrome && bpp == 8 && alphaInfo == kCGImageAlphaNone)
                            {
                                var dst = new byte[w * h];
                                for (int y = 0; y < h; y++)
                                    Marshal.Copy(rawPtr + y * bytesPerRow, dst, y * w, w);
                                return BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, dst, w);
                            }

                            // 8-bit Gray + Alpha
                            if (csModel == kCGColorSpaceModelMonochrome && bpp == 16 &&
                                (alphaInfo == kCGImageAlphaLast || alphaInfo == kCGImageAlphaPremultipliedLast))
                            {
                                var row = new byte[bytesPerRow];
                                var dst = new byte[w * h * 4];
                                bool premul = alphaInfo == kCGImageAlphaPremultipliedLast;
                                for (int y = 0; y < h; y++)
                                {
                                    Marshal.Copy(rawPtr + y * bytesPerRow, row, 0, bytesPerRow);
                                    int di = y * w * 4;
                                    for (int x = 0; x < w; x++)
                                    {
                                        byte g = row[x * 2];
                                        byte a = row[x * 2 + 1];
                                        if (premul && a > 0 && a < 255)
                                            g = (byte)Math.Min(255, (g * 255 + a / 2) / a);
                                        dst[di] = g;
                                        dst[di + 1] = g;
                                        dst[di + 2] = g;
                                        dst[di + 3] = a;
                                        di += 4;
                                    }
                                }
                                return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, dst, w * 4);
                            }

                            // 24-bit RGB
                            if (csModel == kCGColorSpaceModelRGB && bpp == 24 && alphaInfo == kCGImageAlphaNone &&
                                (byteOrder == kCGBitmapByteOrderDefault || byteOrder == kCGBitmapByteOrder32Big))
                            {
                                var row = new byte[bytesPerRow];
                                var dst = new byte[w * h * 3];
                                for (int y = 0; y < h; y++)
                                {
                                    Marshal.Copy(rawPtr + y * bytesPerRow, row, 0, bytesPerRow);
                                    int di = y * w * 3;
                                    for (int x = 0; x < w; x++)
                                    {
                                        dst[di] = row[x * 3 + 2];     // B
                                        dst[di + 1] = row[x * 3 + 1]; // G
                                        dst[di + 2] = row[x * 3];     // R
                                        di += 3;
                                    }
                                }
                                return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, dst, w * 3);
                            }

                            // 32-bit RGBA / RGBX / BGRA / BGRX / ARGB / XRGB
                            if (csModel == kCGColorSpaceModelRGB && bpp == 32 &&
                                (byteOrder == kCGBitmapByteOrderDefault || byteOrder == kCGBitmapByteOrder32Big || byteOrder == kCGBitmapByteOrder32Little))
                            {
                                bool little = byteOrder == kCGBitmapByteOrder32Little;
                                bool hasAlpha = alphaInfo == kCGImageAlphaLast || alphaInfo == kCGImageAlphaFirst ||
                                                alphaInfo == kCGImageAlphaPremultipliedLast || alphaInfo == kCGImageAlphaPremultipliedFirst;
                                bool premul = alphaInfo == kCGImageAlphaPremultipliedLast || alphaInfo == kCGImageAlphaPremultipliedFirst;
                                bool alphaFirst = alphaInfo == kCGImageAlphaFirst || alphaInfo == kCGImageAlphaPremultipliedFirst || alphaInfo == kCGImageAlphaNoneSkipFirst;

                                var row = new byte[bytesPerRow];
                                var dst = new byte[w * h * 4];
                                for (int y = 0; y < h; y++)
                                {
                                    Marshal.Copy(rawPtr + y * bytesPerRow, row, 0, bytesPerRow);
                                    int di = y * w * 4;
                                    for (int x = 0; x < w; x++)
                                    {
                                        int si = x * 4;
                                        byte r, g, b, a;
                                        if (!little)
                                        {
                                            if (alphaFirst) { a = row[si]; r = row[si + 1]; g = row[si + 2]; b = row[si + 3]; }
                                            else { r = row[si]; g = row[si + 1]; b = row[si + 2]; a = row[si + 3]; }
                                        }
                                        else
                                        {
                                            // 32-bit little-endian swaps the 4 bytes relative to big-endian channel order
                                            if (alphaFirst) { b = row[si]; g = row[si + 1]; r = row[si + 2]; a = row[si + 3]; }
                                            else { a = row[si]; b = row[si + 1]; g = row[si + 2]; r = row[si + 3]; }
                                        }
                                        if (!hasAlpha) a = 255;
                                        else if (premul && a > 0 && a < 255)
                                        {
                                            r = (byte)Math.Min(255, (r * 255 + a / 2) / a);
                                            g = (byte)Math.Min(255, (g * 255 + a / 2) / a);
                                            b = (byte)Math.Min(255, (b * 255 + a / 2) / a);
                                        }
                                        dst[di] = b;
                                        dst[di + 1] = g;
                                        dst[di + 2] = r;
                                        dst[di + 3] = a;
                                        di += 4;
                                    }
                                }
                                return BitmapSource.Create(w, h, 96, 96,
                                    hasAlpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, dst, w * 4);
                            }
                        }
                    }
                    finally
                    {
                        CFRelease(rawData);
                    }
                }
            }

            // Fallback: render via CGBitmapContext into DeviceRGB Pbgra32, then convert to Bgra32 / Bgr32
            bool imgHasAlpha = alphaInfo != kCGImageAlphaNone &&
                               alphaInfo != kCGImageAlphaNoneSkipFirst &&
                               alphaInfo != kCGImageAlphaNoneSkipLast;

            int dstStride = w * 4;
            var pixels = new byte[dstStride * h];
            GCHandle pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            IntPtr devRgb = IntPtr.Zero;
            IntPtr ctx = IntPtr.Zero;
            try
            {
                devRgb = CGColorSpaceCreateDeviceRGB();
                uint ctxInfo = kCGBitmapByteOrder32Little | (imgHasAlpha ? kCGImageAlphaPremultipliedFirst : kCGImageAlphaNoneSkipFirst);
                ctx = CGBitmapContextCreate(pin.AddrOfPinnedObject(), (nuint)w, (nuint)h, 8, (nuint)dstStride, devRgb, ctxInfo);
                if (ctx == IntPtr.Zero)
                    throw new InvalidOperationException("CGBitmapContextCreate failed.");
                CGContextDrawImage(ctx, new CGRect { X = 0, Y = 0, Width = w, Height = h }, cgImg);
            }
            finally
            {
                if (ctx != IntPtr.Zero) CGContextRelease(ctx);
                if (devRgb != IntPtr.Zero) CGColorSpaceRelease(devRgb);
                pin.Free();
            }

            if (imgHasAlpha)
            {
                var pbgra = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, dstStride);
                return new FormatConvertedBitmap(pbgra, PixelFormats.Bgra32, null, 0);
            }
            else
            {
                for (int i = 3; i < pixels.Length; i += 4)
                    pixels[i] = 255;
                return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, dstStride);
            }
        }

        public static void Encode(Stream output, BitmapSource source, string uti,
            double? jpegQuality = null, TiffCompressOption? tiffCompression = null)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (!CanWriteType(uti))
                throw new NotSupportedException($"macOS ImageIO does not support writing UTI '{uti}'.");

            int w = source.PixelWidth;
            int h = source.PixelHeight;
            bool isJpeg = string.Equals(uti, "public.jpeg", StringComparison.OrdinalIgnoreCase);

            byte[] encodePixels;
            int encodeStride;
            int encodeBpp;
            uint bitmapInfo;
            bool isGray = false;

            if (!isJpeg && source.Format == PixelFormats.Gray8)
            {
                isGray = true;
                encodeStride = w;
                encodeBpp = 8;
                encodePixels = new byte[w * h];
                for (int y = 0; y < h; y++)
                    Buffer.BlockCopy(source.PixelBuffer, y * source.PixelStride, encodePixels, y * w, w);
                bitmapInfo = kCGImageAlphaNone;
            }
            else
            {
                var bgra = PixelConverter.ToBgra32(source);
                bool emitAlpha = !isJpeg && (source.Format.HasAlpha || HasNonOpaqueAlpha(bgra));
                if (emitAlpha)
                {
                    // Straight RGBA8888 (kCGImageAlphaLast): preserves RGB even when alpha == 0
                    encodeStride = w * 4;
                    encodeBpp = 32;
                    encodePixels = new byte[w * h * 4];
                    for (int i = 0; i < bgra.Length; i += 4)
                    {
                        encodePixels[i] = bgra[i + 2];     // R
                        encodePixels[i + 1] = bgra[i + 1]; // G
                        encodePixels[i + 2] = bgra[i];     // B
                        encodePixels[i + 3] = bgra[i + 3]; // A
                    }
                    bitmapInfo = kCGBitmapByteOrderDefault | kCGImageAlphaLast;
                }
                else
                {
                    encodeStride = w * 3;
                    encodeBpp = 24;
                    encodePixels = new byte[w * h * 3];
                    int di = 0;
                    for (int i = 0; i < bgra.Length; i += 4)
                    {
                        encodePixels[di] = bgra[i + 2];     // R
                        encodePixels[di + 1] = bgra[i + 1]; // G
                        encodePixels[di + 2] = bgra[i];     // B
                        di += 3;
                    }
                    bitmapInfo = kCGBitmapByteOrderDefault | kCGImageAlphaNone;
                }
            }

            GCHandle pin = GCHandle.Alloc(encodePixels, GCHandleType.Pinned);
            IntPtr cfPixelData = IntPtr.Zero;
            IntPtr provider = IntPtr.Zero;
            IntPtr colorSpace = IntPtr.Zero;
            IntPtr cgImg = IntPtr.Zero;
            IntPtr outCfData = IntPtr.Zero;
            IntPtr cfUti = IntPtr.Zero;
            IntPtr dest = IntPtr.Zero;
            IntPtr props = IntPtr.Zero;
            var toRelease = new List<IntPtr>();

            try
            {
                cfPixelData = CFDataCreate(IntPtr.Zero, pin.AddrOfPinnedObject(), encodePixels.Length);
                provider = CGDataProviderCreateWithCFData(cfPixelData);
                colorSpace = isGray ? CGColorSpaceCreateDeviceGray() : CGColorSpaceCreateDeviceRGB();
                cgImg = CGImageCreate((nuint)w, (nuint)h, 8, (nuint)encodeBpp, (nuint)encodeStride,
                    colorSpace, bitmapInfo, provider, IntPtr.Zero, false, 0);
                if (cgImg == IntPtr.Zero)
                    throw new InvalidOperationException("CGImageCreate failed.");

                outCfData = CFDataCreateMutable(IntPtr.Zero, 0);
                cfUti = CFStringCreateWithCString(IntPtr.Zero, uti, kCFStringEncodingUTF8);
                dest = CGImageDestinationCreateWithData(outCfData, cfUti, 1, IntPtr.Zero);
                if (dest == IntPtr.Zero)
                    throw new InvalidOperationException($"CGImageDestinationCreateWithData failed for '{uti}'.");

                if (jpegQuality.HasValue)
                {
                    IntPtr keyCb = GetCfSymbol("kCFTypeDictionaryKeyCallBacks");
                    IntPtr valCb = GetCfSymbol("kCFTypeDictionaryValueCallBacks");
                    props = CFDictionaryCreateMutable(IntPtr.Zero, 2, keyCb, valCb);
                    IntPtr key = GetImageIoConstString("kCGImageDestinationLossyCompressionQuality");
                    double q = Math.Clamp(jpegQuality.Value, 0.01, 1.0);
                    IntPtr num = CFNumberCreate(IntPtr.Zero, kCFNumberFloat64Type, ref q);
                    toRelease.Add(num);
                    CFDictionarySetValue(props, key, num);
                }
                else if (tiffCompression.HasValue && tiffCompression.Value != TiffCompressOption.Default)
                {
                    int compVal = tiffCompression.Value switch
                    {
                        TiffCompressOption.None => 1,
                        TiffCompressOption.Lzw => 5,
                        TiffCompressOption.Zip => 8,
                        TiffCompressOption.Rle => 32773,
                        _ => 1
                    };
                    IntPtr keyCb = GetCfSymbol("kCFTypeDictionaryKeyCallBacks");
                    IntPtr valCb = GetCfSymbol("kCFTypeDictionaryValueCallBacks");
                    props = CFDictionaryCreateMutable(IntPtr.Zero, 2, keyCb, valCb);
                    IntPtr tiffDict = CFDictionaryCreateMutable(IntPtr.Zero, 2, keyCb, valCb);
                    IntPtr tiffKey = GetImageIoConstString("kCGImagePropertyTIFFDictionary");
                    IntPtr compKey = GetImageIoConstString("kCGImagePropertyTIFFCompression");
                    IntPtr compNum = CFNumberCreate(IntPtr.Zero, kCFNumberSInt32Type, ref compVal);
                    toRelease.Add(tiffDict);
                    toRelease.Add(compNum);
                    CFDictionarySetValue(tiffDict, compKey, compNum);
                    CFDictionarySetValue(props, tiffKey, tiffDict);
                }

                CGImageDestinationAddImage(dest, cgImg, props);
                if (!CGImageDestinationFinalize(dest))
                    throw new InvalidOperationException($"CGImageDestinationFinalize failed for '{uti}'.");

                nint outLen = CFDataGetLength(outCfData);
                IntPtr outPtr = CFDataGetBytePtr(outCfData);
                var result = new byte[outLen];
                if (outLen > 0)
                    Marshal.Copy(outPtr, result, 0, (int)outLen);
                output.Write(result, 0, result.Length);
            }
            finally
            {
                foreach (var cf in toRelease) if (cf != IntPtr.Zero) CFRelease(cf);
                if (props != IntPtr.Zero) CFRelease(props);
                if (dest != IntPtr.Zero) CFRelease(dest);
                if (cfUti != IntPtr.Zero) CFRelease(cfUti);
                if (outCfData != IntPtr.Zero) CFRelease(outCfData);
                if (cgImg != IntPtr.Zero) CGImageRelease(cgImg);
                if (colorSpace != IntPtr.Zero) CGColorSpaceRelease(colorSpace);
                if (provider != IntPtr.Zero) CGDataProviderRelease(provider);
                if (cfPixelData != IntPtr.Zero) CFRelease(cfPixelData);
                pin.Free();
            }
        }

        private static bool HasNonOpaqueAlpha(byte[] bgra)
        {
            for (int i = 3; i < bgra.Length; i += 4)
                if (bgra[i] != 255) return true;
            return false;
        }
    }
}

namespace System.Windows.Media.Imaging
{
    using GameRes.MacCompat.Imaging;

    public abstract class BitmapDecoder
    {
        public ReadOnlyCollection<BitmapFrame> Frames { get; protected set; }

        public static BitmapDecoder Create(Stream bitmapStream, BitmapCreateOptions createOptions, BitmapCacheOption cacheOption)
        {
            if (bitmapStream == null)
                throw new ArgumentNullException(nameof(bitmapStream));

            // Peek header to route BMPs through pure C# DIB codec first for game-BMP tolerance
            if (bitmapStream.CanSeek)
            {
                long pos = bitmapStream.Position;
                int b0 = bitmapStream.ReadByte();
                int b1 = bitmapStream.ReadByte();
                bitmapStream.Position = pos;
                if (b0 == 'B' && b1 == 'M')
                    return new BmpBitmapDecoder(bitmapStream, createOptions, cacheOption);
            }
            return new GenericBitmapDecoder(bitmapStream, createOptions, cacheOption);
        }
    }

    internal sealed class GenericBitmapDecoder : BitmapDecoder
    {
        public GenericBitmapDecoder(Stream stream, BitmapCreateOptions createOptions, BitmapCacheOption cacheOption)
        {
            Frames = new ReadOnlyCollection<BitmapFrame>(ImageIOBridge.DecodeFrames(stream, createOptions));
        }
    }

    public sealed class PngBitmapDecoder : BitmapDecoder
    {
        public PngBitmapDecoder(Stream bitmapStream, BitmapCreateOptions createOptions, BitmapCacheOption cacheOption)
        {
            Frames = new ReadOnlyCollection<BitmapFrame>(ImageIOBridge.DecodeFrames(bitmapStream, createOptions));
        }
    }

    public sealed class JpegBitmapDecoder : BitmapDecoder
    {
        public JpegBitmapDecoder(Stream bitmapStream, BitmapCreateOptions createOptions, BitmapCacheOption cacheOption)
        {
            Frames = new ReadOnlyCollection<BitmapFrame>(ImageIOBridge.DecodeFrames(bitmapStream, createOptions));
        }
    }

    public sealed class TiffBitmapDecoder : BitmapDecoder
    {
        public TiffBitmapDecoder(Stream bitmapStream, BitmapCreateOptions createOptions, BitmapCacheOption cacheOption)
        {
            Frames = new ReadOnlyCollection<BitmapFrame>(ImageIOBridge.DecodeFrames(bitmapStream, createOptions));
        }
    }

    public sealed class GifBitmapDecoder : BitmapDecoder
    {
        public GifBitmapDecoder(Stream bitmapStream, BitmapCreateOptions createOptions, BitmapCacheOption cacheOption)
        {
            Frames = new ReadOnlyCollection<BitmapFrame>(ImageIOBridge.DecodeFrames(bitmapStream, createOptions));
        }
    }

    public sealed class BmpBitmapDecoder : BitmapDecoder
    {
        public BmpBitmapDecoder(Stream bitmapStream, BitmapCreateOptions createOptions, BitmapCacheOption cacheOption)
        {
            using var ms = new MemoryStream();
            bitmapStream.CopyTo(ms);
            ms.Position = 0;
            try
            {
                var bmp = BmpCodec.Decode(ms);
                Frames = new ReadOnlyCollection<BitmapFrame>(new[] { BitmapFrame.Create(bmp) });
            }
            catch
            {
                ms.Position = 0;
                Frames = new ReadOnlyCollection<BitmapFrame>(ImageIOBridge.DecodeFrames(ms, createOptions));
            }
        }
    }

    public abstract class BitmapEncoder
    {
        public IList<BitmapFrame> Frames { get; } = new List<BitmapFrame>();
        public abstract void Save(Stream stream);
    }

    public sealed class PngBitmapEncoder : BitmapEncoder
    {
        public override void Save(Stream stream)
        {
            if (Frames.Count == 0)
                throw new InvalidOperationException("No frames to encode.");
            ImageIOBridge.Encode(stream, Frames[0], "public.png");
        }
    }

    public sealed class JpegBitmapEncoder : BitmapEncoder
    {
        public int QualityLevel { get; set; } = 90;

        public override void Save(Stream stream)
        {
            if (Frames.Count == 0)
                throw new InvalidOperationException("No frames to encode.");
            ImageIOBridge.Encode(stream, Frames[0], "public.jpeg", jpegQuality: QualityLevel / 100.0);
        }
    }

    public sealed class BmpBitmapEncoder : BitmapEncoder
    {
        public override void Save(Stream stream)
        {
            if (Frames.Count == 0)
                throw new InvalidOperationException("No frames to encode.");
            BmpCodec.Encode(stream, Frames[0]);
        }
    }

    public sealed class TiffBitmapEncoder : BitmapEncoder
    {
        public TiffCompressOption Compression { get; set; } = TiffCompressOption.Default;

        public override void Save(Stream stream)
        {
            if (Frames.Count == 0)
                throw new InvalidOperationException("No frames to encode.");
            ImageIOBridge.Encode(stream, Frames[0], "public.tiff", tiffCompression: Compression);
        }
    }
}
