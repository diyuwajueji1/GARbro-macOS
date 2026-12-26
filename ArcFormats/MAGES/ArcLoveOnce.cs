using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;

namespace GameRes.Formats.MAGES
{
    [Export(typeof(ArchiveFormat))]
    public class LoveOnceOpener : ArchiveFormat
    {
        public override string Tag { get { return "BIN/LoveOnce"; } }
        public override string Description { get { return "L@ve Once PS3 resource archive"; } }
        public override uint Signature { get { return 0; } } // no header
        public override bool IsHierarchic { get { return false; } }
        public override bool CanWrite { get { return false; } }

        public override ArcFile TryOpen(ArcView filedata)
        {
            if (!string.Equals (Path.GetFileName (filedata.Name), "data.bin", System.StringComparison.OrdinalIgnoreCase))
                return null;
            var listName = VFS.ChangeFileName (filedata.Name, "list.bin");
            if (!VFS.FileExists (listName))
                return null;
            using var filelist = VFS.OpenView (listName);
            long count = filelist.MaxOffset / 0x50;
            if (filelist.MaxOffset % 0x50 != 0 || count > int.MaxValue || !IsSaneCount ((int)count))
                return null;
            var dir = new List<Entry> ((int)count);
            for (long pos = 0; pos < filelist.MaxOffset; pos += 0x50)
            {
                string name = filelist.View.ReadString (pos + 0x10, 0x40);
                if (string.IsNullOrWhiteSpace (name))
                    return null;
                var entry = Create<Entry> (name);
                entry.Size = filelist.View.ReadUInt32 (pos);
                entry.Offset = filelist.View.ReadUInt32 (pos + 8);
                if (!entry.CheckPlacement (filedata.MaxOffset))
                    return null;
                dir.Add (entry);
            }
            return new ArcFile(filedata, this, dir);
        }
    }
}
