//! \file       ArcDX8.cs
//! \date       2022 Jun 05
//! \brief      DxLib archive version 8.
//
// Copyright (C) 2022 by morkt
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
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Text;

namespace GameRes.Formats.DxLib
{
    internal class DXA8PackedEntry : PackedEntry
    {
        public bool HuffmanCompressed { get; set; }
        public uint HuffmanSize { get; set; }
        public uint LZSize { get; set; }
    }

    internal class DxArchive8 : DxArchive
    {
        public byte huffmanMaxKB;

        public DxArchive8 (ArcView arc, ArchiveFormat impl, ICollection<Entry> dir, IDxKey enc, int version, byte huffmanKB)
            : base (arc, impl, dir, enc, version)
        {
            huffmanMaxKB = huffmanKB;
        }
    }

    internal class DxHeaderV8 : DxHeader
    {
        public Dx8Opener.DXA8Flags Flags;
        public byte HuffmanKB;
    }

    [Serializable]
    public class Dx8Scheme : ResourceScheme
    {
        public IDictionary<string, IDxKey> KnownKeys;
    }

    [Export(typeof(ArchiveFormat))]
    public class Dx8Opener : DxOpener
    {
        public override string         Tag { get { return "DXA8"; } }
        public override string Description { get { return "DxLib archive version 8"; } }
        public override uint     Signature { get { return 0x00085844; } }
        public override bool  IsHierarchic { get { return true; } }
        public override bool      CanWrite { get { return false; } }

        public Dx8Opener ()
        {
            Extensions = new string[] { "dxa", "hud", "usi", "med", "dat", "bin", "bcx", "wolf" };
            Signatures = new[] { 0x00085844u };
        }

        Dx8Scheme DefaultScheme = new Dx8Scheme { KnownKeys = new Dictionary<string, IDxKey>() };

        public override ResourceScheme Scheme
        {
            get { return DefaultScheme; }
            set { DefaultScheme = (Dx8Scheme)value; }
        }

        internal enum DXA8Flags : uint
        {
            DXA_FLAG_NO_KEY = 1,
            DXA_FLAG_NO_HEAD_PRESS = 1 << 1,
        }

        [Serializable]
        public class DXAOpts : ResourceOptions
        {
            public byte[] Keyword;
            public string Password;
        }

        public override ResourceOptions GetDefaultOptions ()
        {
            return new DXAOpts { Password = string.Empty };
        }

        public override ResourceOptions GetOptions (object widget)
        {
            if (widget is GUI.WidgetDXA w)
                return new DXAOpts { Keyword = w.PresetBytes, Password = w.ManualPassword };
            return GetDefaultOptions();
        }

        public override object GetAccessWidget ()
        {
            return new GUI.WidgetDXA (DefaultScheme.KnownKeys);
        }

        // Use the same fallback for entry names and manual passwords when
        // the header does not identify a supported code page.
        static int ResolveCodePage (int codePage)
        {
            if (codePage <= 0)
                return 932;
            try
            {
                return Encoding.GetEncoding (codePage).CodePage;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
            {
                return 932;
            }
        }

        public override ArcFile TryOpen (ArcView file)
        {
            if (file.MaxOffset < 0x34)
                return null;
            var dx = new DxHeaderV8
            {
                IndexSize   = file.View.ReadUInt32 (4),
                BaseOffset  = file.View.ReadInt64 (8),
                IndexOffset = file.View.ReadInt64 (0x10),
                FileTable   = file.View.ReadInt64 (0x18),
                DirTable    = file.View.ReadInt64 (0x20),
                CodePage    = ResolveCodePage (file.View.ReadInt32 (0x28)),
                Flags       = (DXA8Flags)file.View.ReadUInt32 (0x2C),
                HuffmanKB   = file.View.ReadByte (0x30)
            };
            if (dx.DirTable >= dx.IndexSize || dx.FileTable >= dx.IndexSize)
                return null;
            if (dx.IndexOffset < 0 || dx.IndexOffset >= file.MaxOffset || file.MaxOffset - dx.IndexOffset > int.MaxValue)
                return null;

            IDxKey key = null;
            var headerBuffer = file.View.ReadBytes (dx.IndexOffset, (uint)(file.MaxOffset - dx.IndexOffset));
            bool isencrypted = (dx.Flags & DXA8Flags.DXA_FLAG_NO_KEY) == 0;

            if (isencrypted)
            {
                var opts = Query<DXAOpts> (arcStrings.ZIPEncryptedNotice);
                if (opts == null || (opts.Keyword == null && opts.Password == null))
                    return null;
                // Presets are already encoded. Manual input stays Unicode until
                // the archive's code page is known.
                key = opts.Keyword != null ? new DxKey8 (opts.Keyword, dx.CodePage)
                                           : new DxKey8 (opts.Password, dx.CodePage);
                Decrypt (headerBuffer, 0, headerBuffer.Length, 0, key.Key);
            }

            if ((dx.Flags & DXA8Flags.DXA_FLAG_NO_HEAD_PRESS) == 0)
            {
                byte[] huffmanBuffer = new byte[headerBuffer.Length];
                headerBuffer.CopyTo (huffmanBuffer, 0);
                HuffmanDecoder decoder = new HuffmanDecoder (huffmanBuffer, (ulong)huffmanBuffer.LongLength);
                byte[] lzBuffer = decoder.Unpack();
                using (var lzStream = new MemoryStream (lzBuffer))
                {
                    headerBuffer = Unpack (lzStream);
                }
            }

            List<Entry> entries;
            using (var reader = IndexReader.Create (dx, 8, new MemoryStream (headerBuffer)))
            {
                entries = reader.Read();
            }
            if (entries == null || entries.Count == 0)
                return null;
            return new DxArchive8 (file, this, entries, key, 8, dx.HuffmanKB);
        }

        public override Stream OpenEntry (ArcFile arc, Entry entry)
        {
            Stream input = arc.File.CreateStream (entry.Offset, entry.Size);
            var dx_arc = arc as DxArchive8;
            if (null == dx_arc)
                return input;
            var dx_ent = (DXA8PackedEntry)entry;
            if (dx_arc.Encryption != null)
            {
                long dec_offset = dx_ent.UnpackedSize;
                var key = dx_arc.Encryption.GetEntryKey (dx_ent.Name);
                input = new EncryptedStream (input, dec_offset, key);
            }

            byte[] tmpBuffer = new byte[dx_ent.Size];
            using (input)
            {
                int total = 0;
                while (total < tmpBuffer.Length)
                {
                    int n = input.Read (tmpBuffer, total, tmpBuffer.Length - total);
                    if (n <= 0) break;
                    total += n;
                }
            }

            if (dx_ent.HuffmanCompressed)
            {
                byte[] buffer = new byte[dx_ent.HuffmanSize];
                var outBufSize = dx_ent.IsPacked ? dx_ent.LZSize : dx_ent.UnpackedSize;
                byte[] outBuffer = new byte[outBufSize];
                Array.Copy (tmpBuffer, buffer, dx_ent.HuffmanSize);
                HuffmanDecoder decoder = new HuffmanDecoder (buffer, dx_ent.HuffmanSize);
                byte[] partTmpBuffer = decoder.Unpack();
                if (dx_arc.huffmanMaxKB != 0xff && outBufSize > dx_arc.huffmanMaxKB * 1024 * 2)
                {
                    int edge = dx_arc.huffmanMaxKB * 1024;
                    Array.Copy (partTmpBuffer, 0, outBuffer, 0, edge);
                    Array.Copy (partTmpBuffer, edge, outBuffer, outBuffer.Length - edge, edge);
                    Array.Copy (tmpBuffer, dx_ent.HuffmanSize, outBuffer, edge, outBufSize - edge * 2);
                    tmpBuffer = outBuffer;
                }
                else
                {
                    tmpBuffer = partTmpBuffer;
                }
            }
            if (dx_ent.IsPacked)
            {
                byte[] buffer = new byte[dx_ent.LZSize];
                Array.Copy (tmpBuffer, buffer, Math.Min (tmpBuffer.Length, buffer.Length));
                using (var tmpMemStream = new MemoryStream (buffer))
                {
                    tmpBuffer = Unpack (tmpMemStream);
                }
            }
            return new BinMemoryStream (tmpBuffer, entry.Name);
        }
    }

    internal sealed class IndexReaderV8 : IndexReader
    {
        readonly int m_entry_size;
        public IndexReaderV8 (DxHeader header, int version, Stream input) : base (header, version, input)
        {
            m_entry_size = 0x48;
        }

        private class DxDirectory
        {
            public long DirOffset;
            public long ParentDirOffset;
            public int FileCount;
            public long FileTable;
        }

        DxDirectory ReadDirEntry ()
        {
            return new DxDirectory
            {
                DirOffset = m_input.ReadInt64(),
                ParentDirOffset = m_input.ReadInt64(),
                FileCount = (int)m_input.ReadInt64(),
                FileTable = m_input.ReadInt64()
            };
        }

        protected override void ReadFileTable (string root, long table_offset)
        {
            m_input.Position = m_header.DirTable + table_offset;
            var dir = ReadDirEntry();
            if (dir.DirOffset != -1 && dir.ParentDirOffset != -1)
            {
                m_input.Position = m_header.FileTable + dir.DirOffset;
                root = Path.Combine (root, ExtractFileName (m_input.ReadInt64()));
            }
            long current_pos = m_header.FileTable + dir.FileTable;
            for (int i = 0; i < dir.FileCount; ++i)
            {
                m_input.Position = current_pos;
                var name_offset = m_input.ReadInt64();
                uint attr = (uint)m_input.ReadInt64();
                m_input.Seek (0x18, SeekOrigin.Current);
                var offset = m_input.ReadInt64();
                if (0 != (attr & 0x10)) // FILE_ATTRIBUTE_DIRECTORY
                {
                    if (0 == offset || table_offset == offset)
                        throw new InvalidFormatException ("Infinite recursion in DXA directory index");
                    ReadFileTable (root, offset);
                }
                else
                {
                    var size = m_input.ReadInt64();
                    var packed_size = m_input.ReadInt64();
                    var huffman_packed_size = m_input.ReadInt64();
                    var entry = FormatCatalog.Instance.Create<DXA8PackedEntry> (Path.Combine (root, ExtractFileName (name_offset)));
                    entry.Offset = m_header.BaseOffset + offset;
                    entry.UnpackedSize = (uint)size;
                    entry.IsPacked = -1 != packed_size;
                    entry.HuffmanCompressed = -1 != huffman_packed_size;
                    entry.HuffmanSize = (uint)huffman_packed_size;
                    entry.LZSize = (uint)packed_size;
                    if (entry.HuffmanCompressed)
                    {
                        var outBufSize = entry.IsPacked ? packed_size : size;
                        var dx8_hdr = (DxHeaderV8)m_header;
                        if (dx8_hdr.HuffmanKB != 0xff && outBufSize > dx8_hdr.HuffmanKB * 1024 * 2)
                        {
                            huffman_packed_size += outBufSize - dx8_hdr.HuffmanKB * 1024 * 2;
                        }
                    }
                    if (entry.IsPacked || entry.HuffmanCompressed)
                        entry.Size = (uint)(huffman_packed_size != -1 ? huffman_packed_size : packed_size);
                    else
                        entry.Size = (uint)size;
                    m_dir.Add (entry);
                }
                current_pos += m_entry_size;
            }
        }
    }
}
