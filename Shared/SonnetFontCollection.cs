using System;

namespace CheryTools.Sonnet.Shared
{
    // TrueType/OpenType collection (.ttc/.otc) helpers that do not touch Unity: a collection bundles
    // several fonts and Unity's runtime importer only reads single-font files, so the first font is
    // rebuilt as a standalone sfnt. Table data is copied byte for byte; only the table directory gets
    // new offsets into the produced file.
    internal static class SonnetFontCollection
    {
        private const uint TtcTag = 0x74746366; // "ttcf"

        internal static bool IsCollection(byte[] data)
        {
            return data != null && data.Length >= 16 && ReadU32(data, 0) == TtcTag;
        }

        internal static byte[] ExtractFirstFont(byte[] data)
        {
            if (!IsCollection(data)) return null;
            uint fontCount = ReadU32(data, 8);
            if (fontCount == 0 || fontCount > 256) return null;
            int directory = (int)ReadU32(data, 12);
            if (directory < 0 || (long)directory + 12 > data.Length) return null;
            uint sfntVersion = ReadU32(data, directory);
            int tableCount = ReadU16(data, directory + 4);
            if (tableCount <= 0 || tableCount > 4096) return null;
            int recordStart = directory + 12;
            if ((long)recordStart + tableCount * 16L > data.Length) return null;

            var tags = new uint[tableCount];
            var checksums = new uint[tableCount];
            var sources = new int[tableCount];
            var lengths = new int[tableCount];
            for (int i = 0; i < tableCount; i++)
            {
                int record = recordStart + i * 16;
                tags[i] = ReadU32(data, record);
                checksums[i] = ReadU32(data, record + 4);
                sources[i] = (int)ReadU32(data, record + 8);
                lengths[i] = (int)ReadU32(data, record + 12);
                if (sources[i] < 0 || lengths[i] < 0 || (long)sources[i] + lengths[i] > data.Length) return null;
            }

            var offsets = new int[tableCount];
            long position = 12 + tableCount * 16L;
            for (int i = 0; i < tableCount; i++)
            {
                offsets[i] = (int)position;
                position = (position + lengths[i] + 3L) & ~3L;
            }
            if (position <= 0 || position > int.MaxValue) return null;

            var output = new byte[(int)position];
            WriteU32(output, 0, sfntVersion);
            WriteU16(output, 4, (ushort)tableCount);
            WriteU16(output, 6, (ushort)ReadU16(data, directory + 6));
            WriteU16(output, 8, (ushort)ReadU16(data, directory + 8));
            WriteU16(output, 10, (ushort)ReadU16(data, directory + 10));
            for (int i = 0; i < tableCount; i++)
            {
                int record = 12 + i * 16;
                WriteU32(output, record, tags[i]);
                WriteU32(output, record + 4, checksums[i]);
                WriteU32(output, record + 8, (uint)offsets[i]);
                WriteU32(output, record + 12, (uint)lengths[i]);
                Buffer.BlockCopy(data, sources[i], output, offsets[i], lengths[i]);
            }
            return output;
        }

        private static uint ReadU32(byte[] data, int offset)
        {
            return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];
        }

        private static int ReadU16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

        private static void WriteU32(byte[] data, int offset, uint value)
        {
            data[offset] = (byte)(value >> 24);
            data[offset + 1] = (byte)(value >> 16);
            data[offset + 2] = (byte)(value >> 8);
            data[offset + 3] = (byte)value;
        }

        private static void WriteU16(byte[] data, int offset, ushort value)
        {
            data[offset] = (byte)(value >> 8);
            data[offset + 1] = (byte)value;
        }
    }
}
