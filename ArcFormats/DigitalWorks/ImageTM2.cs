//! \file       ImageTM2.cs
//! \date       2018 Sep 18
//! \brief      PlayStation2 image format.
//
// Copyright (C) 2018 by morkt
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

using GameRes.Formats.Strings;
using System;
using System.ComponentModel.Composition;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameRes.Formats.DigitalWorks
{
    internal class Tim2MetaData : ImageMetaData
    {
        public int  PaletteSize;
        public int  HeaderSize;
        public int  Colors;
        public byte Alpha;
    }

    [Export(typeof(ImageFormat))]
    public class Tim2Format : ImageFormat
    {
        public override string         Tag { get { return "TIM2"; } }
        public override string Description { get { return "PlayStation/2 image format"; } }
        public override uint     Signature { get { return 0x324D4954; } } // 'TIM2'

        public Tim2Format ()
        {
            Extensions = new string[] { "tm2", "ext" };
            Settings = new[] { AlphaFormat };
        }

        FixedSetSetting AlphaFormat = new FixedSetSetting(Properties.Settings.Default)
        {
            Name = "TIM2AlphaFormat",
            Text = arcStrings.Tim2AlphaFormat,
            ValuesSet = new[] { "Opaque", "PS2", "RGBA" },
        };

        public override ImageMetaData ReadMetaData (IBinaryStream file)
        {
            var header = file.ReadHeader (0x40);
            byte bpp = header[0x23];
            switch (bpp)
            {
            case 1: bpp = 16; break;
            case 2: bpp = 24; break;
            case 3: bpp = 32; break;
            case 4: bpp = 4; break; //16color
            case 5: bpp = 8; break;
            default: return null;
            }
            byte alpha;
            switch (AlphaFormat.Get<String>())
            {
                case "Opaque": alpha = 0; break;
                case "PS2": alpha = 7; break;
                case "RGBA":
                default: alpha = 8; break;
            }
            return new Tim2MetaData {
                Width  = header.ToUInt16 (0x24),
                Height = header.ToUInt16 (0x26),
                BPP    = bpp,
                PaletteSize = header.ToInt32 (0x14),
                HeaderSize = header.ToUInt16 (0x1C),
                Colors  = header.ToUInt16 (0x1E),
                Alpha = alpha,
            };
        }

        public override ImageData Read (IBinaryStream file, ImageMetaData info)
        {
            var reader = new Tim2Reader (file, (Tim2MetaData)info);
            var pixels = reader.Unpack();
            return ImageData.Create (info, reader.Format, reader.Palette, pixels);
        }

        public override void Write (Stream file, ImageData image)
        {
            throw new System.NotImplementedException ("Tim2Format.Write not implemented");
        }
    }

    internal class Tim2Reader
    {
        IBinaryStream   m_input;
        Tim2MetaData    m_info;

        public PixelFormat    Format { get; private set; }
        public BitmapPalette Palette { get; private set; }

        public Tim2Reader (IBinaryStream input, Tim2MetaData info)
        {
            m_input = input;
            m_info = info;
            switch (info.BPP)
            {
                case 4:  Format = PixelFormats.Indexed4; break;
                case 8:  Format = PixelFormats.Indexed8; break;
                case 16: Format = PixelFormats.Bgr555; break;
                case 24: Format = PixelFormats.Bgr24;  break;
                case 32: Format = PixelFormats.Bgra32; break;
            }
        }

        public byte[] Unpack ()
        {
            m_input.Position = 0x10 + m_info.HeaderSize;
            int stride = checked ((int)((m_info.Width * m_info.BPP + 7) / 8));
            int image_size = checked (stride * m_info.iHeight);
            if (image_size == 0 || image_size > m_input.Length - m_input.Position)
                throw new InvalidFormatException();
            var output = m_input.ReadBytes (image_size);
            if (m_info.BPP <= 8)
                Palette = ReadPalette (m_info.Colors, m_info.Alpha);

            if (m_info.BPP == 4)
            {
                // TIM2 stores the first pixel in the low nibble. Indexed4 expects it first in the high nibble.
                for (int i = 0; i < output.Length; ++i)
                    output[i] = (byte)(output[i] >> 4 | output[i] << 4);
            }
            if (m_info.BPP >= 24)
            {
                int step = m_info.BPP / 8;
                for (int i = 0; i < image_size; i += step)
                {
                    (output[i], output[i+2]) = (output[i+2], output[i]);
                    if (step == 4 && m_info.Alpha != 8)
                        output[i+3] = m_info.Alpha == 0 ? (byte)255 : (byte)Math.Min (255, output[i+3] * 2);
                }
            }
            return output;
        }

        BitmapPalette ReadPalette (int color_num, byte alpha)
        {
            if (color_num != 16 && color_num != 256)
                throw new InvalidFormatException();
            var format = alpha == 7 ? PaletteFormat.RgbA7 : alpha == 0 ? PaletteFormat.RgbX : PaletteFormat.RgbA;
            var source = ImageFormat.ReadColorMap (m_input.AsStream, color_num, format);
            if (color_num == 16)
                return new BitmapPalette (source);
            var color_map = new Color[color_num];

            int parts = color_num / 32;
            const int blocks = 2;
            const int rows = 2;
            const int colors = 8;

            int dst = 0;
            for (int part = 0; part < parts; part++)
            for (int block = 0; block < blocks; block++)
            for (int row = 0; row < rows; row++)
            {
                int src = (part * rows * blocks + row * rows + block) * colors;
                Array.Copy (source, src, color_map, dst, colors);
                dst += colors;
            }
            return new BitmapPalette (color_map);
        }
    }
}
