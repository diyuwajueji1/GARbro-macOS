//! \file       ArcSpVM.cs
//! \date       2018 May 02
//! \brief      Unity SpVM resources deserializer.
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

using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Formats.Nrbf;
using System.IO;
using System.Linq;

namespace GameRes.Formats.Unity
{
    [Export(typeof(ArchiveFormat))]
    public class BytesOpener : ArchiveFormat
    {
        public override string         Tag { get { return "BYTES/UNITY"; } }
        public override string Description { get { return "Unity engine resource archive"; } }
        public override uint     Signature { get { return 0; } }
        public override bool  IsHierarchic { get { return false; } }
        public override bool      CanWrite { get { return false; } }

        public override ArcFile TryOpen (ArcView file)
        {
            if (!file.Name.EndsWith ("DAT.bytes", StringComparison.OrdinalIgnoreCase))
                return null;
            var inf_name = file.Name.Substring (0, file.Name.Length - "DAT.bytes".Length);
            inf_name += "INF.bytes";
            if (!VFS.FileExists (inf_name))
                return null;
            using (var inf = VFS.OpenStream (inf_name))
            {
                var list = ReadLinkerInfoList (inf);
                if (null == list || 0 == list.Count)
                    return null;
                var base_name = Path.GetFileNameWithoutExtension (file.Name);
                string type = "";
                if (base_name.StartsWith ("WAVE", StringComparison.OrdinalIgnoreCase))
                    type = "audio";
                else if (base_name.StartsWith ("CG", StringComparison.OrdinalIgnoreCase))
                    type = "image";
                var dir = list.Select (e => new Entry {
                    Name = e.name, Type = type, Offset = e.offset, Size = (uint)e.size
                }).ToList();
                return new ArcFile (file, this, dir);
            }
        }
        /// <summary>
        /// Safely decodes SpVM INF.bytes NRBF payload using System.Formats.Nrbf
        /// without invoking BinaryFormatter on untrusted game files.
        /// </summary>
        private static List<LinkerInfo> ReadLinkerInfoList (Stream inf)
        {
            var root = NrbfDecoder.Decode (inf) as ClassRecord;
            if (root == null || !root.TypeName.FullName.StartsWith ("System.Collections.Generic.List`1", StringComparison.Ordinal))
                return null;
            int size = root.HasMember ("_size") ? Convert.ToInt32 (root.GetRawValue ("_size")) : 0;
            if (size <= 0 || !root.HasMember ("_items"))
                return null;
            var itemsRec = root.GetRawValue ("_items") as SZArrayRecord<SerializationRecord>;
            if (itemsRec == null)
                return null;
            var rawItems = itemsRec.GetArray (allowNulls: true);
            int count = Math.Min (size, rawItems.Length);
            var list = new List<LinkerInfo> (count);
            for (int i = 0; i < count; ++i)
            {
                if (rawItems[i] is not ClassRecord rec)
                    continue;
                string name = null;
                int offset = 0, len = 0;
                foreach (var member in rec.MemberNames)
                {
                    if (member.Contains ("name", StringComparison.OrdinalIgnoreCase))
                        name = rec.GetRawValue (member) as string;
                    else if (member.Contains ("offset", StringComparison.OrdinalIgnoreCase))
                        offset = Convert.ToInt32 (rec.GetRawValue (member));
                    else if (member.Contains ("size", StringComparison.OrdinalIgnoreCase))
                        len = Convert.ToInt32 (rec.GetRawValue (member));
                }
                if (!string.IsNullOrEmpty (name))
                    list.Add (new LinkerInfo { name = name, offset = offset, size = len });
            }
            return list;
        }
    }

    [Serializable]
    public class LinkerInfo
    {
        public string   name { get; set; }
        public int    offset { get; set; }
        public int      size { get; set; }
    }
}
