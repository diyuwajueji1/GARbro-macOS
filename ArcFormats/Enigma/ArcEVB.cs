//! \file       ArcEVB.cs
//! \date       2025-12-27
//! \brief      Enigma Virtual Box resource archive.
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


// Adapted for standalone EVB data archives. No executable container support.
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Text;
using GameRes.Utility;

namespace GameRes.Formats.Enigma
{
    [Export(typeof(ArchiveFormat))]
    public class EvbPackOpener : ArchiveFormat
    {
        public override string Tag => "EVB";
        public override string Description => "Enigma Virtual Box resource archive";
        public override uint Signature => 0x00425645; // EVB\0
        public override bool IsHierarchic => true;

        const int IndexStart = 0x4F;
        const int MaxIndexSize = 64 << 20;
        const int MaxPackedBlock = 64 << 20;
        const int MaxUnpackedSize = 256 << 20;
        static readonly Encoding NameEncoding = new UnicodeEncoding (false, false, true);
        enum NodeType : byte { AbsoluteDrive = 1, File, Folder }

        public override ArcFile TryOpen (ArcView file)
        {
            if (file.MaxOffset < IndexStart + 4 || file.View.ReadUInt32 (0) != Signature)
                return null;
            long dataOffset = 0x44L + file.View.ReadUInt32 (0x40);
            if (dataOffset < IndexStart + 4 || dataOffset > file.MaxOffset || dataOffset - IndexStart > MaxIndexSize)
                return null;
            // The first record starts three bytes after the root count.
            int roots = (int)(file.View.ReadUInt32 (0x4C) & 0xFFFFFF);
            if (!IsSaneCount (roots))
                return null;

            var index = file.View.ReadBytes (IndexStart, (uint)(dataOffset - IndexStart));
            var entries = new List<Entry>();
            var stack = new Stack<(string Path, int Remaining)>();
            stack.Push (("", roots));
            int pos = 0, nodes = 0, nameBudget = 16 << 20;
            while (stack.Count != 0)
            {
                var parent = stack.Pop();
                if (parent.Remaining == 0)
                    continue;
                if (!IsSaneCount (++nodes) || pos > index.Length - 21)
                    return null;
                stack.Push ((parent.Path, parent.Remaining - 1));
                int children = LittleEndian.ToInt32 (index, pos + 12);
                pos += 16;
                int start = pos;
                while (pos <= index.Length - 2 && LittleEndian.ToUInt16 (index, pos) != 0)
                {
                    pos += 2;
                    if (pos - start > 510)
                        return null;
                }
                if (pos == start || pos > index.Length - 3)
                    return null;
                string name;
                try { name = NameEncoding.GetString (index, start, pos - start); }
                catch (DecoderFallbackException) { return null; }
                pos += 2;
                var kind = (NodeType)index[pos++];
                if (kind == NodeType.AbsoluteDrive)
                {
                    if (!char.IsAsciiLetter (name[0]))
                        return null;
                    name = name.Substring (0, 1);
                }
                else if (!IsValidEntryName (name) || name == "." || name == ".."
                         || name.Contains ('/') || name.Contains ('\\') || name.Contains (':'))
                    return null;
                string path = Path.Combine (parent.Path, name);
                nameBudget -= path.Length;
                if (path.Length > 4096 || nameBudget < 0)
                    return null;

                if (kind == NodeType.File)
                {
                    if (pos > index.Length - 53)
                        return null;
                    var entry = Create<PackedEntry> (path);
                    entry.UnpackedSize = LittleEndian.ToUInt32 (index, pos + 2);
                    entry.Size = LittleEndian.ToUInt32 (index, pos + 49);
                    entry.Offset = dataOffset;
                    entry.IsPacked = entry.Size != entry.UnpackedSize;
                    if (entry.Size > file.MaxOffset - dataOffset ||
                        (entry.IsPacked && (entry.Size < 23 || entry.UnpackedSize == 0 ||
                                            entry.UnpackedSize > MaxUnpackedSize)))
                        return null;
                    entries.Add (entry);
                    dataOffset += entry.Size;
                    pos += 53;
                }
                else if (kind == NodeType.Folder || kind == NodeType.AbsoluteDrive)
                {
                    if (children < 0 || children >= 0x40000 || stack.Count >= 64)
                        return null;
                    // Drive records share four bytes with the next record.
                    pos += kind == NodeType.Folder ? 25 : -4;
                    if (pos > index.Length)
                        return null;
                    stack.Push ((path, children));
                }
                else
                    return null;
            }
            if (entries.Count == 0 || index.Length - pos > 4)
                return null;
            return new ArcFile (file, this, entries);
        }

        public override Stream OpenEntry (ArcFile arc, Entry entry)
        {
            if (entry is not PackedEntry packed || !packed.IsPacked)
                return base.OpenEntry (arc, entry);

            var view = arc.File.View;
            uint header = view.ReadUInt32 (entry.Offset);
            if (header < 20 || header >= entry.Size || (header - 8) % 12 != 0 ||
                packed.UnpackedSize == 0 || packed.UnpackedSize > MaxUnpackedSize)
                throw new InvalidFormatException ("Invalid EVB block table.");
            uint count = (header - 8) / 12;
            if (count > 0x10000 || count > packed.UnpackedSize)
                throw new InvalidFormatException ("Invalid EVB block count.");
            uint remaining = entry.Size - header;
            var sizes = new uint[count];
            for (int i = 0; i < sizes.Length; ++i)
            {
                uint size = view.ReadUInt32 (entry.Offset + 8 + i * 12);
                if (size < 3 || size > remaining || size > MaxPackedBlock)
                    throw new InvalidFormatException ("Invalid EVB block size.");
                sizes[i] = size;
                remaining -= size;
            }
            if (remaining != 0)
                throw new InvalidFormatException ("Inconsistent EVB block table.");

            var output = new byte[packed.UnpackedSize];
            int written = 0;
            long offset = entry.Offset + header;
            foreach (uint size in sizes)
            {
                var input = view.ReadBytes (offset, size);
                if (input.Length != size)
                    throw new InvalidFormatException ("Truncated EVB block.");
                written += new ApultraDecoder (input).Expand (output.AsSpan (written));
                offset += size;
            }
            if (written != output.Length)
                throw new InvalidFormatException ("Unexpected EVB output size.");
            return new BinMemoryStream (output, entry.Name);
        }
    }
}
