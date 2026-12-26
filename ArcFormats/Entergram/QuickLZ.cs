// QuickLZ data compression library
// Copyright (C) 2006-2011 Lasse Mikkel Reinhold
// lar@quicklz.com
//
// QuickLZ can be used for free under the GPL 1, 2 or 3 license (where anything
// released into public must be open source) or under a commercial license if such
// has been acquired (see http://www.quicklz.com/order.html). The commercial license
// does not cover derived or ported versions created by third parties under GPL.
//
// Only a subset of the C library has been ported, namely level 1 and 3 not in
// streaming mode.
//
// Version: 1.5.0 final

// SPDX-License-Identifier: GPL-2.0-only
// Source: https://raw.githubusercontent.com/robottwo/quicklz/29e9d46fe39e052220626f321814545468f1d8b5/csharp/QuickLZ.cs
// Modified 2026-12-26 for GARbro-macOS: decoder only, bounded block reads,
// checked lengths and references, no compressor or streaming state.

using System;
using System.IO;

namespace GameRes.Formats.Entergram
{
    internal static class QuickLZ
    {
        // The caller processes one independent block at a time. Only the output
        // needs to be resident, including when the block is stored verbatim.
        private const int MaxOutput = 256 * 1024 * 1024;

        internal static bool TryReadHeader(BinaryReader input, uint blockSize, out byte flags, out uint size)
        {
            flags = 0;
            size = 0;
            if (blockSize < 3)
                return false;
            flags = input.ReadByte();
            int level = (flags >> 2) & 3;
            if ((flags & 0xF0) != 0x40 || (level != 1 && level != 3))
                return false;
            uint header = (flags & 2) != 0 ? 9u : 3u;
            if (blockSize < header)
                return false;
            uint stored = header == 9 ? input.ReadUInt32() : input.ReadByte();
            size = header == 9 ? input.ReadUInt32() : input.ReadByte();
            if (stored != blockSize || size > MaxOutput)
                return false;

            uint payload = stored - header;
            if ((flags & 1) == 0)
                return size == payload;
            // A control word covers 31 tokens. The largest level 1 match
            // emits 255 bytes from three input bytes, level 3 emits 258 from four.
            return payload >= 5 && size > 0 && size <= 85L * payload;
        }

        internal static byte[] Decompress(Stream block, uint expectedSize)
        {
            using var reader = new BinaryReader(block);
            if (block.Length > uint.MaxValue || !TryReadHeader(reader, (uint)block.Length, out byte flags, out uint size)
                || size != expectedSize)
                throw new InvalidDataException("Invalid QuickLZ block header.");

            var output = new byte[size];
            if ((flags & 1) == 0)
            {
                block.ReadExactly(output, 0, output.Length);
                return output;
            }

            bool level1 = ((flags >> 2) & 3) == 1;
            int[] table = level1 ? new int[4096] : null;
            if (level1)
                Array.Fill(table, -1);
            int nextHash = 0;
            int dst = 0;
            uint control = 1;
            while (dst < output.Length)
            {
                if (control == 1)
                {
                    control = reader.ReadUInt32();
                    if ((control & 0x80000000) == 0)
                        throw new InvalidDataException("Invalid QuickLZ control word.");
                }
                bool match = (control & 1) != 0;
                control >>= 1;
                int start = dst;
                if (!match)
                {
                    output[dst++] = reader.ReadByte();
                }
                else
                {
                    int src, count;
                    if (level1)
                    {
                        int token = reader.ReadUInt16();
                        src = table[token >> 4];
                        count = (token & 15) == 0 ? reader.ReadByte() : (token & 15) + 2;
                    }
                    else
                    {
                        int distance = ReadLevel3(reader, out count);
                        src = dst - distance;
                    }
                    if (src < 0 || src >= dst || count < 3 || count > output.Length - dst - 4)
                        throw new InvalidDataException("Invalid QuickLZ match.");
                    // Matches can overlap their source.
                    for (int i = 0; i < count; ++i)
                        output[dst++] = output[src++];
                }
                if (level1)
                {
                    // Hash complete literal triples, plus the first triple of a match.
                    int last = match ? start : dst - 3;
                    while (nextHash <= last)
                    {
                        int i = nextHash++;
                        int value = output[i] | (output[i+1] << 8) | (output[i+2] << 16);
                        table[((value >> 12) ^ value) & 4095] = i;
                    }
                    if (match)
                        nextHash = dst;
                }
            }
            if (block.Position != block.Length)
                throw new InvalidDataException("Unexpected data after QuickLZ block.");
            return output;
        }

        // Read only the bytes required by the level 3 token's prefix.
        private static int ReadLevel3(BinaryReader input, out int length)
        {
            int token = input.ReadByte();
            length = 3;
            if ((token & 3) == 0)
                return token >> 2;
            token |= input.ReadByte() << 8;
            if ((token & 2) == 0)
                return token >> 2;
            if ((token & 1) == 0)
            {
                length = ((token >> 2) & 15) + 3;
                return token >> 6;
            }
            if ((token & 127) != 3)
            {
                token |= input.ReadByte() << 16;
                length = ((token >> 2) & 31) + 2;
                return token >> 7;
            }
            length = ((token >> 7) & 255) + 3;
            return (token >> 15) | (input.ReadUInt16() << 1);
        }
    }
}
