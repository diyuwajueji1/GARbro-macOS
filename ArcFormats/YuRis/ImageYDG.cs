//! \file       ImageYDG.cs
//! \date       Sun Apr 12 15:08:10 2026
//! \brief      YU-RIS compressed image.
//
// Copyright (C) 2026 by morkt
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to
// deal in the Software without restriction, including without limitation the
// rights to use, copy, modify, merge, publish, distribute, sublicense, and/or
// sell copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
// FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
// IN THE SOFTWARE.
//

using GameRes.Formats.MacImaging;
using GameRes.Formats.QoiCodec;
using GameRes.Utility;
using System;
using System.ComponentModel.Composition;
using System.IO;
using System.Windows.Media;

namespace GameRes.Formats.YuRis
{
    internal class YdgMetaData : ImageMetaData
    {
        public int HeaderLength;
    }

    internal class YdgSlice
    {
        public uint   Offset;
        public uint   Size;
        public int    X;
        public int    Y;
        public int    Height;
    }

    [Export(typeof(ImageFormat))]
    public class YdgFormat : ImageFormat
    {
        public override string         Tag { get { return "YDG"; } }
        public override string Description { get { return "YU-RIS compressed image format"; } }
        public override uint     Signature { get { return 0x00474459; } } // 'YDG\0'

        public YdgFormat ()
        {
            Extensions = new string[] { "ydg" };
        }

        public override ImageMetaData ReadMetaData (IBinaryStream stream)
        {
            if (stream.Length < 0x30)
                return null;
            var header = stream.ReadHeader (0x30);
            if (!header.AsciiEqual ("YDG\0"))
                return null;
            if (!header.AsciiEqual (4, "YU-RIS"))
                return null;
            int headerLength = header.ToInt32 (0x10);
            int width = header.ToUInt16 (0x20);
            int height = header.ToUInt16 (0x22);
            if (headerLength < 0x24 || headerLength > stream.Length - 4 || !WebPSlice.ValidCanvas (width, height))
                return null;
            return new YdgMetaData
            {
                Width        = (uint)width,
                Height       = (uint)height,
                BPP          = 32,
                HeaderLength = headerLength,
            };
        }

        public override ImageData Read (IBinaryStream stream, ImageMetaData info)
        {
            var meta = (YdgMetaData) info;
            try
            {
                var reader = new YdgReader (stream, meta);
                return ImageData.Create (meta, PixelFormats.Bgra32, null, reader.Unpack ());
            }
            catch (EndOfStreamException)
            {
                throw new InvalidFormatException ("Truncated YDG image.");
            }
        }

        public override void Write (Stream file, ImageData image)
        {
            throw new NotImplementedException ("YdgFormat.Write not implemented");
        }
    }

    internal sealed class YdgReader
    {
        readonly IBinaryStream m_input;
        readonly YdgMetaData   m_info;
        readonly int           m_stride;

        public YdgReader (IBinaryStream input, YdgMetaData info)
        {
            m_input = input;
            m_info = info;
            m_stride = checked (4 * info.iWidth);
        }

        public byte[] Unpack ()
        {
            var slices = ReadSlices ();
            var output = new byte[checked (m_stride * m_info.iHeight)];
            // Keep only one compressed strip and one ImageIO frame in memory.
            foreach (var slice in slices)
            {
                m_input.Position = slice.Offset;
                var data = m_input.ReadBytes ((int)slice.Size);
                if (data.Length != slice.Size)
                    throw new InvalidFormatException ("Truncated YDG strip.");
                if (Binary.AsciiEqual (data, 0, "RIFF") && Binary.AsciiEqual (data, 8, "WEBP"))
                    WebPSlice.CopyTo (data, output, m_stride, slice.X, slice.Y, slice.Height);
                else
                    DecodeQoi (data, slice, output);
            }
            return output;
        }

        YdgSlice[] ReadSlices ()
        {
            m_input.Position = m_info.HeaderLength;
            int count = m_input.ReadInt32 ();
            long tableEnd = m_input.Position + 16L * count;
            if (count <= 0 || count > m_info.iHeight || tableEnd > m_input.Length)
                throw new InvalidFormatException ("Invalid YDG strip count.");
            var slices = new YdgSlice[count];
            int y = 0;
            for (var i = 0; i < slices.Length; i++)
            {
                var slice = new YdgSlice
                {
                    Offset = m_input.ReadUInt32 (),
                    Size   = m_input.ReadUInt32 (),
                    X      = m_input.ReadUInt16 (),
                    Y      = y,
                    Height = m_input.ReadUInt16 (),
                };
                m_input.ReadUInt32 ();
                if (slice.Offset < tableEnd || slice.Size < 14 || slice.Size > WebPSlice.MaxEncodedSize
                    || (long)slice.Offset + slice.Size > m_input.Length || slice.X >= m_info.iWidth
                    || slice.Height == 0 || slice.Height > m_info.iHeight - y)
                    throw new InvalidFormatException ("Invalid YDG strip bounds.");
                y += slice.Height;
                slices[i] = slice;
            }
            return slices;
        }

        void DecodeQoi (byte[] data, YdgSlice slice, byte[] output)
        {
            using (var input = new BinMemoryStream (data))
            {
                if (0x66696F71 != input.ReadInt32 ()) // "qoif"
                    throw new InvalidFormatException ("Invalid QOI signature.");
                int width = (int)Binary.BigEndian (input.ReadUInt32 ());
                int height = (int)Binary.BigEndian (input.ReadUInt32 ());
                int channels = input.ReadByte ();
                int colorspace = input.ReadByte ();
                if (width <= 0 || width > m_info.iWidth - slice.X || height <= 0 || height > slice.Height
                    || (channels != 3 && channels != 4) || colorspace > 1)
                    throw new InvalidFormatException ("Invalid YDG QOI strip.");
                var qoi = new QoiDecodeStream (input);
                uint pixel = 0;
                int run = 0;
                for (int row = 0; row < height; ++row)
                {
                    int dst = (slice.Y + row) * m_stride + 4 * slice.X;
                    for (int x = 0; x < width; ++x)
                    {
                        if (run == 0)
                            run = qoi.Read (out pixel);
                        --run;
                        output[dst++] = (byte)pixel;
                        output[dst++] = (byte)(pixel >> 8);
                        output[dst++] = (byte)(pixel >> 16);
                        output[dst++] = (byte)(pixel >> 24);
                    }
                }
                if (run != 0)
                    throw new InvalidFormatException ("QOI run exceeds strip dimensions.");
            }
        }
    }
}
