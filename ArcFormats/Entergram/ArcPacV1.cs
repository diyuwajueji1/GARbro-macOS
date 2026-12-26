// SPDX-License-Identifier: MIT
// Adapted from crskycode/GARbro, ArcFormats/Entergram/ArcPacV1.cs
// https://github.com/crskycode/GARbro/blob/e5de6d7ce057dae3ad81eacb11824d8df3144656/ArcFormats/Entergram/ArcPacV1.cs
// Copyright (c) 2014-2020 morkt. See LICENSE-UPSTREAM-MIT.

using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Text;

namespace GameRes.Formats.Entergram
{
    [Export(typeof(ArchiveFormat))]
    public class PacOpenerV1 : ArchiveFormat
    {
        public override string Tag => "PacV1/Entergram";
        public override string Description => "Entergram Unity resource archive";
        public override uint Signature => 0x20434150;
        public override bool IsHierarchic => true;
        public override bool CanWrite => false;

        private static readonly byte[] Header = Encoding.ASCII.GetBytes("PAC VER-1.00\0\0\0\0");
        private static readonly Encoding FileNameEncoding = new UTF8Encoding(false, true);

        public override ArcFile TryOpen(ArcView file)
        {
            if (file.MaxOffset < Header.Length + 0x30 || !file.View.BytesEqual(0, Header))
                return null;

            bool compressed = Path.GetFileNameWithoutExtension(file.Name).EndsWith("_c", StringComparison.OrdinalIgnoreCase);
            using var input = file.CreateStream();
            using var reader = new BinaryReader(input);
            var entries = ReadDirectory(reader, compressed, 8) ?? ReadDirectory(reader, compressed, 10);
            return entries == null ? null : new ArcFile(file, this, entries);
        }

        // Records are interleaved with their payloads. Both numeric fields are
        // little-endian Int64 values, with two extra bytes each in the wider layout.
        private List<Entry> ReadDirectory(BinaryReader reader, bool compressed, int fieldWidth)
        {
            var input = reader.BaseStream;
            input.Position = Header.Length;
            var entries = new List<Entry>();
            var nameBytes = new byte[32];
            while (input.Position < input.Length)
            {
                if (input.Length - input.Position < nameBytes.Length + 2 * fieldWidth || !IsSaneCount(entries.Count + 1))
                    return null;
                input.ReadExactly(nameBytes, 0, nameBytes.Length);
                int n = Array.IndexOf(nameBytes, (byte)0);
                if (n <= 0)
                    return null;
                string name;
                try { name = FileNameEncoding.GetString(nameBytes, 0, n); }
                catch (DecoderFallbackException) { return null; }
                if (!IsValidEntryName(name))
                    return null;

                // The stored offset identifies the fields immediately before the payload.
                long fields = input.Position;
                if (reader.ReadInt64() != fields)
                    return null;
                input.Position = fields + fieldWidth;
                long length = reader.ReadInt64();
                long offset = fields + 2 * fieldWidth;
                if (length < 0 || length > uint.MaxValue || length > input.Length - offset)
                    return null;

                var entry = Create<PackedEntry>(name);
                entry.Offset = offset;
                entry.Size = entry.UnpackedSize = (uint)length;
                entry.IsPacked = compressed && length != 0;
                if (entry.IsPacked)
                {
                    input.Position = offset;
                    if (!QuickLZ.TryReadHeader(reader, entry.Size, out _, out uint unpackedSize))
                        return null;
                    entry.UnpackedSize = unpackedSize;
                }
                entries.Add(entry);
                input.Position = offset + length;
            }
            return entries.Count == 0 ? null : entries;
        }

        public override Stream OpenEntry(ArcFile arc, Entry entry)
        {
            if (entry is not PackedEntry packed || !packed.IsPacked)
                return base.OpenEntry(arc, entry);
            using var stream = arc.File.CreateStream(entry.Offset, entry.Size);
            return new MemoryStream(QuickLZ.Decompress(stream, packed.UnpackedSize), writable: false);
        }
    }
}
