// SPDX-License-Identifier: Zlib
// Altered C# adaptation of Emmanuel Marty's apultra standalone block decompressor.
// https://github.com/emmanuel-marty/apultra/blob/8f340057d7402c10da3d9c76c599f9ab83b8a22d/src/expand.c
// Uses bounded spans, no external dictionary, and forward copies for overlapping matches.
/*
 * expand.c - decompressor implementation
 *
 * Copyright (C) 2019 Emmanuel Marty
 *
 * This software is provided 'as-is', without any express or implied
 * warranty.  In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would be
 *    appreciated but is not required.
 * 2. Altered source versions must be plainly marked as such, and must not be
 *    misrepresented as being the original software.
 * 3. This notice may not be removed or altered from any source distribution.
 */

using System;

namespace GameRes.Formats.Enigma
{
    internal ref struct ApultraDecoder
    {
        ReadOnlySpan<byte> m_input;
        int m_control;
        int m_mask;

        public ApultraDecoder (ReadOnlySpan<byte> input)
        {
            m_input = input;
        }

        int NextByte ()
        {
            if (m_input.IsEmpty)
                throw new InvalidFormatException ("Truncated EVB compression block.");
            int value = m_input[0];
            m_input = m_input[1..];
            return value;
        }

        int Bit ()
        {
            if (m_mask == 0)
            {
                m_control = NextByte();
                m_mask = 0x80;
            }
            int value = (m_control & m_mask) == 0 ? 0 : 1;
            m_mask >>= 1;
            return value;
        }

        int Gamma ()
        {
            int value = 1;
            do
            {
                if (value > int.MaxValue / 2)
                    throw new InvalidFormatException ("Invalid EVB match code.");
                value = (value << 1) | Bit();
            }
            while (Bit() != 0);
            return value;
        }

        public int Expand (Span<byte> output)
        {
            if (output.IsEmpty)
                throw new InvalidFormatException ("Missing EVB output space.");
            output[0] = (byte)NextByte();
            int written = 1;
            int distance = 0;
            int bias = 3;
            for (;;)
            {
                int length;
                if (Bit() == 0)
                {
                    if (written == output.Length)
                        throw new InvalidFormatException ("EVB literal exceeds entry size.");
                    output[written++] = (byte)NextByte();
                    bias = 3;
                    continue;
                }
                if (Bit() == 0)
                {
                    // After a literal, code 2 reuses the last match distance.
                    int high = Gamma() - bias;
                    if (high >= 0)
                    {
                        if (high > written >> 8)
                            throw new InvalidFormatException ("Invalid EVB match distance.");
                        distance = (high << 8) | NextByte();
                    }
                    length = Gamma();
                    if (high >= 0)
                    {
                        int extra = distance < 128 || distance >= 32000 ? 2 : distance >= 1280 ? 1 : 0;
                        if (length > output.Length - written - extra)
                            throw new InvalidFormatException ("EVB match exceeds entry size.");
                        length += extra;
                    }
                }
                else if (Bit() == 0)
                {
                    int command = NextByte();
                    if (command == 0)
                        return written;
                    distance = command >> 1;
                    length = 2 + (command & 1);
                }
                else
                {
                    int offset = (Bit() << 3) | (Bit() << 2) | (Bit() << 1) | Bit();
                    if (offset > written || written == output.Length)
                        throw new InvalidFormatException ("Invalid EVB single-byte match.");
                    output[written] = offset == 0 ? (byte)0 : output[written - offset];
                    ++written;
                    bias = 3;
                    continue;
                }

                if (distance <= 0 || distance > written || length > output.Length - written)
                    throw new InvalidFormatException ("Invalid EVB match.");
                bias = 2;
                for (int i = 0; i < length; ++i, ++written)
                    output[written] = output[written - distance];
            }
        }
    }
}
