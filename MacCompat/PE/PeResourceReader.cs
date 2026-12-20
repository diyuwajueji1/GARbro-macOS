// GARbro-macOS - Pure C# PE32/PE32+ resource (.rsrc) parser replacing Win32 kernel32 resource APIs
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GameRes.MacCompat.PE
{
    public sealed class PeResourceReader : IDisposable
    {
        private readonly byte[] m_data;
        private readonly List<PeSection> m_sections = new List<PeSection>();
        private readonly Dictionary<string, Dictionary<string, (uint Offset, uint Size)>> m_resources =
            new Dictionary<string, Dictionary<string, (uint, uint)>>(StringComparer.OrdinalIgnoreCase);

        private struct PeSection
        {
            public uint VirtualAddress;
            public uint VirtualSize;
            public uint RawOffset;
            public uint RawSize;
        }

        public PeResourceReader(string filename)
        {
            m_data = File.ReadAllBytes(filename);
            Parse();
        }

        private void Parse()
        {
            if (m_data.Length < 0x40 || m_data[0] != (byte)'M' || m_data[1] != (byte)'Z')
                throw new InvalidDataException("Not a valid MZ/PE executable.");

            uint peOffset = BitConverter.ToUInt32(m_data, 0x3C);
            if (peOffset + 0x18 > m_data.Length ||
                m_data[peOffset] != (byte)'P' || m_data[peOffset + 1] != (byte)'E' ||
                m_data[peOffset + 2] != 0 || m_data[peOffset + 3] != 0)
                throw new InvalidDataException("Not a valid PE executable.");

            ushort sectionCount = BitConverter.ToUInt16(m_data, (int)peOffset + 6);
            ushort optHeaderSize = BitConverter.ToUInt16(m_data, (int)peOffset + 20);
            int optOffset = (int)peOffset + 24;
            if (optOffset + 2 > m_data.Length)
                return;

            ushort magic = BitConverter.ToUInt16(m_data, optOffset);
            int dataDirOffset;
            if (magic == 0x010B) dataDirOffset = optOffset + 96;      // PE32
            else if (magic == 0x020B) dataDirOffset = optOffset + 112; // PE32+
            else return;

            // Data directory index 2 = Resource Table
            int rsrcDirEntry = dataDirOffset + 2 * 8;
            if (rsrcDirEntry + 8 > m_data.Length)
                return;
            uint rsrcRva = BitConverter.ToUInt32(m_data, rsrcDirEntry);
            uint rsrcSize = BitConverter.ToUInt32(m_data, rsrcDirEntry + 4);
            if (rsrcRva == 0 || rsrcSize == 0)
                return;

            int secTableOffset = optOffset + optHeaderSize;
            for (int i = 0; i < sectionCount; i++)
            {
                int o = secTableOffset + i * 40;
                if (o + 40 > m_data.Length) break;
                m_sections.Add(new PeSection
                {
                    VirtualSize = BitConverter.ToUInt32(m_data, o + 8),
                    VirtualAddress = BitConverter.ToUInt32(m_data, o + 12),
                    RawSize = BitConverter.ToUInt32(m_data, o + 16),
                    RawOffset = BitConverter.ToUInt32(m_data, o + 20),
                });
            }

            if (!TryRvaToOffset(rsrcRva, out uint rsrcBase))
                return;

            WalkDirectory(rsrcBase, rsrcBase, 0, null, null);
        }

        private bool TryRvaToOffset(uint rva, out uint fileOffset)
        {
            foreach (var sec in m_sections)
            {
                uint span = Math.Max(sec.VirtualSize, sec.RawSize);
                if (rva >= sec.VirtualAddress && rva < sec.VirtualAddress + span)
                {
                    uint delta = rva - sec.VirtualAddress;
                    if (delta < sec.RawSize && sec.RawOffset + delta < m_data.Length)
                    {
                        fileOffset = sec.RawOffset + delta;
                        return true;
                    }
                }
            }
            fileOffset = 0;
            return false;
        }

        private void WalkDirectory(uint rsrcBase, uint dirOffset, int level, string typeName, string resName)
        {
            if (level > 3 || dirOffset + 16 > m_data.Length)
                return;

            ushort namedCount = BitConverter.ToUInt16(m_data, (int)dirOffset + 12);
            ushort idCount = BitConverter.ToUInt16(m_data, (int)dirOffset + 14);
            int total = namedCount + idCount;
            uint entryOff = dirOffset + 16;

            for (int i = 0; i < total; i++, entryOff += 8)
            {
                if (entryOff + 8 > m_data.Length) break;
                uint nameOrId = BitConverter.ToUInt32(m_data, (int)entryOff);
                uint dataOrSub = BitConverter.ToUInt32(m_data, (int)entryOff + 4);

                string label;
                if ((nameOrId & 0x80000000u) != 0)
                {
                    uint strOff = rsrcBase + (nameOrId & 0x7FFFFFFFu);
                    if (strOff + 2 > m_data.Length) continue;
                    ushort charLen = BitConverter.ToUInt16(m_data, (int)strOff);
                    int byteLen = charLen * 2;
                    if (strOff + 2 + byteLen > m_data.Length) continue;
                    label = Encoding.Unicode.GetString(m_data, (int)strOff + 2, byteLen);
                }
                else
                {
                    label = "#" + nameOrId;
                }

                bool isSubdir = (dataOrSub & 0x80000000u) != 0;
                uint target = rsrcBase + (dataOrSub & 0x7FFFFFFFu);

                if (level == 0 && isSubdir)
                {
                    WalkDirectory(rsrcBase, target, 1, label, null);
                }
                else if (level == 1 && isSubdir)
                {
                    WalkDirectory(rsrcBase, target, 2, typeName, label);
                }
                else if (!isSubdir && typeName != null && resName != null)
                {
                    if (target + 16 > m_data.Length) continue;
                    uint dataRva = BitConverter.ToUInt32(m_data, (int)target);
                    uint dataSize = BitConverter.ToUInt32(m_data, (int)target + 4);
                    if (TryRvaToOffset(dataRva, out uint dataOff) && dataOff + dataSize <= m_data.Length)
                    {
                        if (!m_resources.TryGetValue(typeName, out var byName))
                        {
                            byName = new Dictionary<string, (uint, uint)>(StringComparer.OrdinalIgnoreCase);
                            m_resources[typeName] = byName;
                        }
                        if (!byName.ContainsKey(resName))
                            byName[resName] = (dataOff, dataSize);
                    }
                }
            }
        }

        private bool TryFind(string name, string type, out (uint Offset, uint Size) loc)
        {
            loc = default;
            if (string.IsNullOrEmpty(type) || string.IsNullOrEmpty(name))
                return false;
            if (!m_resources.TryGetValue(type, out var byName))
                return false;
            return byName.TryGetValue(name, out loc);
        }

        public byte[] GetResource(string name, string type)
        {
            if (!TryFind(name, type, out var loc))
                return null;
            var dst = new byte[loc.Size];
            Buffer.BlockCopy(m_data, (int)loc.Offset, dst, 0, dst.Length);
            return dst;
        }

        public int ReadResource(string name, string type, byte[] dest, int pos)
        {
            if (!TryFind(name, type, out var loc))
                return 0;
            int len = Math.Min(dest.Length - pos, (int)loc.Size);
            if (len > 0)
                Buffer.BlockCopy(m_data, (int)loc.Offset, dest, pos, len);
            return len;
        }

        public uint GetResourceSize(string name, string type)
        {
            return TryFind(name, type, out var loc) ? loc.Size : 0;
        }

        public IEnumerable<string> EnumTypes() => m_resources.Keys.ToList();

        public IEnumerable<string> EnumNames(string type)
        {
            if (string.IsNullOrEmpty(type) || !m_resources.TryGetValue(type, out var byName))
                return Enumerable.Empty<string>();
            return byName.Keys.ToList();
        }

        public void Dispose() { }
    }
}
