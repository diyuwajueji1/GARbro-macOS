//! \file       PackageFile.cs
//! \date       2018 Aug 30
//! \brief      Unity GX4Lib deserializer.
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
using System.Formats.Nrbf;
using System.IO;

namespace GameRes.Gx4Lib
{
    public class PackageFile
    {
        /// <summary>
        /// Safely decodes Unity GX4Lib NRBF index stream using System.Formats.Nrbf
        /// without invoking BinaryFormatter on untrusted game files.
        /// </summary>
        public PFHeaders Deserialize (Stream input)
        {
            var root = NrbfDecoder.Decode (input) as ClassRecord;
            if (null == root)
                return null;
            string fullName = root.TypeName.FullName;
            PFHeaders result;
            if (fullName.Contains ("UnityEngine.AudioClip", StringComparison.Ordinal))
                result = new PFAudioHeaders();
            else if (fullName.Contains ("UnityEngine.Texture2D", StringComparison.Ordinal))
                result = new PFImageHeaders();
            else
                result = new PFHeaders();

            if (root.HasMember ("headers") && root.GetRawValue ("headers") is SZArrayRecord<SerializationRecord> arr)
            {
                var raw = arr.GetArray (allowNulls: true);
                var list = new List<PFHeader> (raw.Length);
                foreach (var item in raw)
                {
                    if (item is not ClassRecord hr)
                        continue;
                    var hdr = new PFHeader
                    {
                        FileName = hr.HasMember ("FileName") ? hr.GetRawValue ("FileName") as string : null,
                        readStartBytePos = hr.HasMember ("readStartBytePos") ? Convert.ToInt64 (hr.GetRawValue ("readStartBytePos")) : 0,
                        ByteLength = hr.HasMember ("ByteLength") ? Convert.ToInt64 (hr.GetRawValue ("ByteLength")) : 0,
                    };
                    list.Add (hdr);
                }
                result.headers = list.ToArray();
            }
            return result;
        }
    }

    [Serializable]
    public class PFHeader
    {
        public string   FileName;
        public long     readStartBytePos;
        public long     ByteLength;
    }

    [Serializable]
    public class PFHeaders
    {
        public PFHeader[] headers;
    }

    [Serializable]
    public class PFAudioHeaders : PFHeaders
    {
    }

    [Serializable]
    public class PFImageHeaders : PFHeaders
    {
    }
}
