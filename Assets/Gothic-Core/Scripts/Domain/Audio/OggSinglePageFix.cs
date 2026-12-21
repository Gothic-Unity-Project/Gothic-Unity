using System;
using System.Collections.Generic;

namespace Gothic.Core.Domain.Audio
{
    /// <summary>
    /// NVorbis never returns from ReadSamples when an Ogg Vorbis file's only audio page is also its last (end of stream)
    /// page - a short line. The Chronicles of Myrtana 2.0 (Gothic 2 mod) has such lines (the hero's
    /// DIA_JORN_Q101_HELLO_15_02, 0.9 s): the game froze at its first dialog. The fix moves the end-of-stream mark to an
    /// empty page behind it; the decoded samples are cut to the length the file declares.
    /// </summary>
    public static class OggSinglePageFix
    {
        private const byte _endOfStreamFlag = 4;
        private const int _pageHeaderSize = 27;

        /// <summary>
        /// The fixed file and the declared length (samples per channel), or null if it isn't the bad case.
        /// </summary>
        public static byte[] TryFix(byte[] data, out long declaredSamples)
        {
            declaredSamples = 0;
            var pages = ReadPages(data);
            if (pages == null || pages.Count < 2)
                return null;

            var last = pages[^1];
            if ((data[last.Offset + 5] & _endOfStreamFlag) == 0 || last.Granule <= 0)
                return null;

            // Only the bad case: every page before the last one is a header page (granule 0, no audio yet).
            for (var i = 0; i < pages.Count - 1; i++)
            {
                if (pages[i].Granule != 0)
                    return null;
            }

            declaredSamples = last.Granule;
            var fixedData = new byte[data.Length + _pageHeaderSize + 1];
            Buffer.BlockCopy(data, 0, fixedData, 0, data.Length);

            // The last audio page without the end-of-stream mark, its checksum again.
            fixedData[last.Offset + 5] = (byte)(fixedData[last.Offset + 5] & ~_endOfStreamFlag);
            WriteChecksum(fixedData, last.Offset, last.Length);

            // An empty end-of-stream page: same stream, same granule, next sequence number, one empty segment.
            var end = data.Length;
            Buffer.BlockCopy(data, last.Offset, fixedData, end, _pageHeaderSize);
            fixedData[end + 5] = _endOfStreamFlag;
            WriteUInt(fixedData, end + 18, ReadUInt(data, last.Offset + 18) + 1);
            fixedData[end + 26] = 1;
            fixedData[end + 27] = 0;
            WriteChecksum(fixedData, end, _pageHeaderSize + 1);
            return fixedData;
        }

        private struct Page
        {
            public int Offset;
            public int Length;
            public long Granule;
        }

        private static List<Page> ReadPages(byte[] data)
        {
            var pages = new List<Page>();
            var offset = 0;
            while (offset + _pageHeaderSize <= data.Length)
            {
                if (data[offset] != 'O' || data[offset + 1] != 'g' || data[offset + 2] != 'g' || data[offset + 3] != 'S')
                    return null;

                var segmentCount = data[offset + 26];
                if (offset + _pageHeaderSize + segmentCount > data.Length)
                    return null;

                var bodySize = 0;
                for (var i = 0; i < segmentCount; i++)
                    bodySize += data[offset + _pageHeaderSize + i];

                var length = _pageHeaderSize + segmentCount + bodySize;
                if (offset + length > data.Length)
                    return null;

                pages.Add(new Page { Offset = offset, Length = length, Granule = BitConverter.ToInt64(data, offset + 6) });
                offset += length;
            }
            return offset == data.Length ? pages : null;
        }

        private static void WriteChecksum(byte[] data, int offset, int length)
        {
            WriteUInt(data, offset + 22, 0);
            uint crc = 0;
            for (var i = 0; i < length; i++)
            {
                crc ^= (uint)data[offset + i] << 24;
                for (var bit = 0; bit < 8; bit++)
                    crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
            }
            WriteUInt(data, offset + 22, crc);
        }

        private static uint ReadUInt(byte[] data, int offset) => BitConverter.ToUInt32(data, offset);

        private static void WriteUInt(byte[] data, int offset, uint value)
        {
            data[offset] = (byte)value;
            data[offset + 1] = (byte)(value >> 8);
            data[offset + 2] = (byte)(value >> 16);
            data[offset + 3] = (byte)(value >> 24);
        }
    }
}
